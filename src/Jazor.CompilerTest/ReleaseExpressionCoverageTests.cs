using System.Runtime.Loader;
using System.Text.Json;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public Task Interpolation_UsesTheVirtualToStringSlotDespiteGenericOverloads() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private class Display
            {
                public override string ToString() => "display";
                public string ToString<T>() => "generic";
            }

            public static string Run()
            {
                var display = new Display();
                return $"{display}:{display.ToString<int>()}";
            }
        }
        """);

    [TestMethod]
    public Task EnumFormats_PreserveSignedWidthAndForcedFlagNames() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private enum Small : sbyte { Low = 1, High = -128 }
            private enum Short : short { Low = 1, High = -32768 }
            private enum Word : int { Low = 1, High = int.MinValue }
            private enum Wide : long { Low = 1, High = long.MinValue }

            public static string Run()
            {
                Small small = Small.High | Small.Low;
                Short middle = Short.High | Short.Low;
                Word word = Word.High | Word.Low;
                Wide wide = Wide.High | Wide.Low;
                return $"[{null,4}]{small:f}|{middle:F}|{word:G}|{wide:g}|{small:d}|{middle:D}|{word:x}|{wide:X}";
            }
        }
        """);

    [TestMethod]
    public Task EmptyAndSinglePartHandlers_PreserveConstructionAndAppendOrder() => AssertMatchesClrAsync(""""
        using System.Runtime.CompilerServices;

        public static class Subject
        {
            private static string trace = "";

            [InterpolatedStringHandler]
            public struct Handler
            {
                private const string Marker = "C";

                public Handler(int literalLength, int formattedCount)
                {
                    trace += $"{Marker}{literalLength}{formattedCount}";
                }

                public void AppendLiteral(string value) { trace += value; }
                public void AppendFormatted(int value) { trace += $"{value}"; }
            }

            private static void Write(Handler handler) { trace += "W"; }

            public static string Run()
            {
                trace = "";
                Write($"");
                Write($"x");
                Write($"{7}");
                Write($"x{8}");
                return trace;
            }
        }
        """");

    [TestMethod]
    public Task ExtensionDeconstructionExpression_ReturnsWrittenTupleAndEvaluatesReceiverOnce() => AssertMatchesClrAsync("""
        using Helpers;

        namespace Helpers
        {
            public static class Projections
            {
                extension(Subject.Pair pair)
                {
                    public void Deconstruct(out int left, out int right)
                    {
                        left = pair.Value;
                        right = pair.Value + 1;
                    }
                }
            }
        }

        public static class Subject
        {
            public sealed class Pair
            {
                public int Value { get; }
                public Pair(int value) { Value = value; }
            }

            private static int calls;
            private static Pair GetPair() => new Pair(++calls);

            public static string Run()
            {
                calls = 0;
                int left = 0, right = 0;
                var result = ((left, right) = GetPair());
                return $"{calls}:{left},{right}:{result.left},{result.right}";
            }
        }
        """);

    [TestMethod]
    [DataRow("public Handler() { } public Handler(int literalLength, int formattedCount) : this() { }", "public void AppendLiteral(string value) { }")]
    [DataRow("public Handler(int literalLength, int formattedCount, params int[] rest) { }", "public void AppendLiteral(string value) { }")]
    [DataRow("public Handler(int literalLength, int formattedCount) { }", "public ref int Get() => ref slot; public void AppendLiteral(string value) { }")]
    [DataRow("public Handler(int literalLength, int formattedCount) { }", "public ref readonly int Get() => ref slot; public void AppendLiteral(string value) { }")]
    public async Task HandlerWithoutSupportedStorageProtocol_RejectsAtAuthoredSource(string constructor, string members)
    {
        var compilation = Compile($$"""
            using System.Runtime.CompilerServices;

            public static class Subject
            {
                private static int slot;

                [InterpolatedStringHandler]
                public struct Handler
                {
                    {{constructor}}
                    {{members}}
                }

                private static void Write(Handler handler) { }
                public static void Run() => Write($"text");
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(() => ConvertAsync(compilation));
        StringAssert.Contains(error.Message, "stateless source struct");
        Assert.AreEqual("Handler", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    private static CSharpCompilation Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, "Subject.cs");
        var compilation = CSharpCompilation.Create(nameof(ReleaseExpressionCoverageTests), [tree], TestMetadataReferences.Net11.Add(
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptPropertyPathAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.AsEnumerable()));
        return compilation;
    }

    private static async Task<string> ConvertAsync(CSharpCompilation compilation)
    {
        var converter = new AstConverter(compilation.GetTypeByMetadataName("Subject")!,
            compilation.GetSemanticModel(compilation.SyntaxTrees.Single()));
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        return module.ToKnRECMAScript();
    }

    private static async Task AssertMatchesClrAsync(string source)
    {
        var compilation = Compile(source);
        using var image = new MemoryStream();
        var emit = compilation.Emit(image);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        image.Position = 0;
        var context = new AssemblyLoadContext(nameof(ReleaseExpressionCoverageTests), isCollectible: true);
        string expected;
        try
        {
            expected = (string)context.LoadFromStream(image).GetType("Subject")!.GetMethod("Run")!.Invoke(null, null)!;
        }
        finally
        {
            context.Unload();
        }

        var script = await ConvertAsync(compilation);
        var directory = RepositoryTemp.CreateDirectory("jazor-release-expression-");
        try
        {
            await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "subject.mjs"), script);
            var test = Path.Combine(directory, "subject.test.mjs");
            await File.WriteAllTextAsync(test, $$"""
                import assert from "node:assert/strict";
                import { Run } from "./subject.mjs";
                globalThis.__jazorTest("expression lowering matches CLR", () => {
                    assert.equal(Run(), {{JsonSerializer.Serialize(expected)}});
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(directory, test, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
