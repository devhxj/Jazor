using System.Runtime.Loader;
using System.Text.Json;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class AstConverterInterpolatedHandlerTests
{
    [TestMethod]
    public async Task Convert_SourceHandlers_MatchClrConstructorAppendAndCallOrder()
    {
        var compilation = Compile("""
            static string trace = "";
            static int Mark(int value) { trace += $"({value})"; return value; }
            static Sink GetSink(int id) { Mark(7); return new Sink(id); }

            public sealed class Sink
            {
                public int Id { get; }
                public Sink(int id) { Id = id; }

                public void Write(int mode, [InterpolatedStringHandlerArgument("", nameof(mode))] Handler handler, int end)
                {
                    trace += $"W{Id}{mode}{end}";
                }

                public void WriteReceiver([InterpolatedStringHandlerArgument("")] ReceiverHandler handler)
                {
                    trace += $"W{Id}";
                }
            }

            [InterpolatedStringHandler]
            public sealed class ReceiverHandler
            {
                public ReceiverHandler(int literalLength, int formattedCount, Sink receiver)
                {
                    trace += $"C{receiver.Id}";
                }

                public void AppendLiteral(string value) { trace += value; }
                public void AppendFormatted(int value) { trace += $"F{value}"; }
            }

            [InterpolatedStringHandler]
            public sealed class Handler
            {
                private int mode;
                public Handler(int literalLength, int formattedCount, Sink sink, int mode, out bool enabled)
                {
                    trace += $"C{literalLength}{formattedCount}{sink.Id}{mode}";
                    enabled = mode != 0;
                    this.mode = mode;
                }

                public bool AppendLiteral(string value)
                {
                    trace += value;
                    return mode != 1;
                }

                public bool AppendFormatted<T>(T value, int alignment = 0, string format = "")
                {
                    trace += $"F{alignment}{format}";
                    return mode != 2;
                }
            }

            [InterpolatedStringHandler]
            public sealed class VoidHandler
            {
                public VoidHandler(int literalLength, int formattedCount) { trace += $"V{literalLength}{formattedCount}"; }
                public void AppendLiteral(string value) { trace += value; }
                public void AppendFormatted<T>(T value) { trace += "F"; }
            }

            public sealed class Converted
            {
                public int Value { get; }
                public Converted(int value) { Value = value; }
                public static implicit operator Converted(int value)
                {
                    trace += "I";
                    return new Converted(value);
                }
            }

            [InterpolatedStringHandler]
            public sealed class ConvertedHandler
            {
                public ConvertedHandler(int literalLength, int formattedCount, Converted input)
                {
                    trace += $"C{input.Value}";
                }

                public bool AppendLiteral(string value) { trace += value; return true; }
                public bool AppendFormatted(Converted input) { trace += $"F{input.Value}"; return true; }
            }

            private static void WriteConverted(Converted input, [InterpolatedStringHandlerArgument(nameof(input))] ConvertedHandler handler, int end)
            {
                trace += $"W{input.Value}{end}";
            }

            public static string RunConverted()
            {
                trace = "";
                WriteConverted(end: Mark(9), input: Mark(2), handler: $"a{Mark(4)}");
                return trace;
            }

            private static void WriteRepeated(int mode, [InterpolatedStringHandlerArgument(nameof(mode), nameof(mode))] RepeatedHandler handler, int end = 9)
            {
                trace += $"W{mode}{end}";
            }

            [InterpolatedStringHandler]
            public sealed class RepeatedHandler
            {
                public RepeatedHandler(int literalLength, int formattedCount, int first, int second, out bool enabled)
                {
                    trace += $"C{first}{second}";
                    enabled = first != 0;
                }
                public void AppendFormatted(int value) => trace += $"F{value}";
            }

            public static string RunRepeated(int mode)
            {
                trace = "";
                WriteRepeated(mode: Mark(mode), handler: $"{Mark(4)}");
                return trace;
            }

            private static void WriteVoid(VoidHandler handler) { trace += "W"; }

            [InterpolatedStringHandler]
            public sealed class NestedCaptureHandler
            {
                public NestedCaptureHandler(int literalLength, int formattedCount, int mode) => trace += $"C{mode}";
                public void AppendFormatted(int value) => trace += $"F{value}";
            }

            private static int Inner(int mode, [InterpolatedStringHandlerArgument(nameof(mode))] NestedCaptureHandler handler)
            {
                trace += $"I{mode}";
                return mode;
            }

            private static void Outer(
                int mode,
                [InterpolatedStringHandlerArgument(nameof(mode))] NestedCaptureHandler first,
                [InterpolatedStringHandlerArgument(nameof(mode))] NestedCaptureHandler second)
            {
                trace += $"O{mode}";
            }

            public static string RunNestedCaptures()
            {
                trace = "";
                Outer(Mark(2), $"{Inner(Mark(3), $"{Mark(4)}")}", $"{Mark(5)}");
                return trace;
            }

            public static string Run(int mode)
            {
                trace = "";
                GetSink(6).Write(mode: Mark(mode), handler: $"a{Mark(4),5:X}" + $"b{Mark(5)}", end: Mark(9));
                return trace;
            }

            public static string RunNamed()
            {
                trace = "";
                GetSink(6).Write(end: Mark(9), mode: Mark(3), handler: $"a{Mark(4),-5:X}{Mark(5),0}{Mark(6):D}");
                return trace;
            }

            public static string RunReceiverOnly()
            {
                trace = "";
                GetSink(6).WriteReceiver($"a{Mark(4)}");
                return trace;
            }

            public static string RunVoid()
            {
                trace = "";
                WriteVoid($"a{Mark(4)}" + $"b{Mark(5)}");
                return trace;
            }

            public static string RunOrdinary(int value) => $"ordinary {value}";
            [InterpolatedStringHandler]
            public struct NestedHandler
            {
                public NestedHandler(int literalLength, int formattedCount) => Record("N");
                public void AppendLiteral(string value) => Record(value);
                public void AppendFormatted<T>(T value) => Record("F");
            }

            static void WriteNested(NestedHandler handler) { trace += "W"; }
            public static string RunNested(int value)
            {
                trace = "";
                WriteNested($"nested {value}");
                return trace;
            }

            public static void Record(string text) { trace += text; }

            static void WriteTopLevel(TopLevelHandler handler) { trace += "W"; }
            public static string RunTopLevel(int value)
            {
                trace = "";
                WriteTopLevel($"value {value}");
                return trace;
            }

            static void WriteStateless(int mode, [InterpolatedStringHandlerArgument(nameof(mode))] StatelessHandler handler)
            {
                trace += "W";
            }

            public static string RunStateless(int mode)
            {
                trace = "";
                WriteStateless(mode, $"a{Mark(mode == 1 ? 4 : 6)}b{Mark(5)}");
                return trace;
            }
            """, """
            [InterpolatedStringHandler]
            public struct TopLevelHandler
            {
                public TopLevelHandler(int literalLength, int formattedCount) { }
                public void AppendLiteral(string value) => Fixture.Record(value);
                public void AppendFormatted<T>(T value) => Fixture.Record("F");
            }

            [InterpolatedStringHandler]
            public struct StatelessHandler
            {
                public StatelessHandler(int literalLength, int formattedCount, int mode, out bool enabled)
                {
                    Fixture.Record($"C{literalLength}{formattedCount}");
                    enabled = mode != 0;
                }

                public bool AppendLiteral(string value)
                {
                    Fixture.Record(value);
                    return true;
                }

                public bool AppendFormatted(int value)
                {
                    Fixture.Record($"F{value}");
                    return value != 4;
                }
            }
            """);
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        image.Position = 0;
        var context = new AssemblyLoadContext("interpolated-handler", isCollectible: true);
        try
        {
            var type = context.LoadFromStream(image).GetType("Fixture")!;
            var cases = new[] { ("Run", (int?)0), ("Run", 1), ("Run", 2), ("Run", 3), ("RunNamed", null), ("RunVoid", null), ("RunOrdinary", 55),
                ("RunConverted", null), ("RunRepeated", 0), ("RunRepeated", 2), ("RunTopLevel", 6), ("RunNested", 9), ("RunStateless", 0), ("RunStateless", 1), ("RunStateless", 2), ("RunReceiverOnly", null), ("RunNestedCaptures", null) };
            var assertions = new List<string>();
            foreach (var (name, value) in cases)
            {
                var expected = (string)type.GetMethod(name)!.Invoke(null, value is int n ? [n] : null)!;
                assertions.Add(FormattableString.Invariant($"assert.equal({name}({value}), {JsonSerializer.Serialize(expected)});"));
            }

            var module = (await Convert(compilation))!;
            Assert.HasCount(1, module.Body.OfType<Acornima.Ast.ClassDeclaration>()
                .Where(declaration => declaration.Id!.Name == "NestedHandler"));
            var script = module.ToKnRECMAScript();
            Assert.AreEqual(script, (await Convert(compilation))!.ToKnRECMAScript());
            var root = Path.Combine(RepositoryTemp.Root, "interpolated-handler-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
                var testPath = Path.Combine(root, "test.mjs");
                await File.WriteAllTextAsync(testPath, """
                    import { Run, RunNamed, RunVoid, RunOrdinary, RunConverted, RunRepeated, RunTopLevel, RunNested, RunStateless, RunReceiverOnly, RunNestedCaptures } from './app.mjs';
                    import assert from 'node:assert/strict';
                    globalThis.__jazorTest('CLR interpolated string handlers', () => {
                    """ + Environment.NewLine + string.Join(Environment.NewLine, assertions) + Environment.NewLine + "});");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
        finally
        {
            context.Unload();
        }
    }

    [TestMethod]
    [DataRow("public int State;", DisplayName = "Handler with instance state")]
    [DataRow("public void Mutate(ref int value) { }", DisplayName = "Handler with a byref member")]
    public async Task Convert_UnsupportedTopLevelStructHandler_ReportsTheAuthoredInterpolation(string unsupportedMember)
    {
        var compilation = Compile("""
            static void Write(UnsupportedHandler handler) { }
            public static void Run(int value) => Write($"{value}");
            """, $$"""
            [InterpolatedStringHandler]
            public struct UnsupportedHandler
            {
                {{unsupportedMember}}
                public UnsupportedHandler(int literalLength, int formattedCount) { }
                public void AppendFormatted(int value) { }
            }
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("stateless source struct captured by the Jazor module", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("interpolated-handler.cs", location.SourceTree!.FilePath);
        Assert.AreEqual("$\"{value}\"", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_StatefulNestedStructHandler_ReportsTheAuthoredDeclaration()
    {
        var compilation = Compile("""
            [InterpolatedStringHandler]
            public struct Handler
            {
                public int State;
                public Handler(int literalLength, int formattedCount) { }
                public void AppendFormatted(int value) { }
            }
            static void Write(Handler handler) { }
            public static void Run(int value) => Write($"{value}");
            """);
        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(() => Convert(compilation));
        Assert.Contains("stateless source struct", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("interpolated-handler.cs", location.SourceTree!.FilePath);
        Assert.AreEqual("Handler", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_StatelessHandlerReceiverAssignment_ReportsTheAuthoredAssignment()
    {
        var compilation = Compile("""
            static void Write(Handler handler) { }
            public static void Run(int value) => Write($"{value}");
            """, """
            [InterpolatedStringHandler]
            public struct Handler
            {
                public Handler(int literalLength, int formattedCount) { }
                public void AppendFormatted(int value) { this = default; }
            }
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("Assigning a source struct receiver", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("interpolated-handler.cs", location.SourceTree!.FilePath);
        Assert.AreEqual("this = default", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ConditionalReceiverDependency_ReportsAuthoredInterpolation()
    {
        var compilation = Compile("""
            public sealed class Sink
            {
                public void Write([InterpolatedStringHandlerArgument("")] Handler handler) { }
            }

            [InterpolatedStringHandler]
            public sealed class Handler
            {
                public Handler(int literalLength, int formattedCount, Sink sink) { }
                public void AppendFormatted(int value) { }
            }

            public static void Run(Sink? sink, int value) => sink?.Write($"{value}");
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("This invocation cannot supply a handler receiver dependency", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("interpolated-handler.cs", location.SourceTree!.FilePath);
        Assert.AreEqual("$\"{value}\"", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_BaseReceiverDependency_ReportsAuthoredInterpolation()
    {
        var compilation = Compile("""
            public class Sink
            {
                public void Write([InterpolatedStringHandlerArgument("")] Handler handler) { }
            }

            public sealed class Derived : Sink
            {
                public void Run() => base.Write($"base");
            }

            [InterpolatedStringHandler]
            public sealed class Handler
            {
                public Handler(int literalLength, int formattedCount, Sink receiver) { }
                public void AppendLiteral(string value) { }
            }
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("This invocation cannot supply a handler receiver dependency", failure.Message);
        Assert.AreEqual("$\"base\"", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("""$"input" """, "$\"input\"")]
    [DataRow("""(Handler)(Handler)$"input" """, "(Handler)$\"input\"")]
    public async Task Convert_InHandlerParameter_ReportsAuthoredConversion(string argument, string expected)
    {
        var compilation = Compile($$"""
            [InterpolatedStringHandler]
            public sealed class Handler
            {
                public Handler(int literalLength, int formattedCount) { }
                public void AppendLiteral(string value) { }
            }

            private static void Write(in Handler handler) { }
            public static void Run() => Write({{argument}});
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("The receiving parameter must pass the handler by value", failure.Message);
        Assert.AreEqual(expected, failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("""new Sink(value, $"{value}")""", "$\"{value}\"", DisplayName = "Constructor interpolation dependency")]
    [DataRow("""Write(value, $"{new Sink(value, $"inner {value}")}")""",
        "$\"inner {value}\"", DisplayName = "Nested constructor must not use outer invocation captures")]
    public async Task Convert_ConstructorHandlerArgumentDependency_ReportsAuthoredInterpolation(string expression, string expected)
    {
        var compilation = Compile($$"""
            public sealed class Sink
            {
                public Sink(int mode, [InterpolatedStringHandlerArgument(nameof(mode))] Handler handler) { }
            }

            [InterpolatedStringHandler]
            public sealed class Handler
            {
                public Handler(int literalLength, int formattedCount, int mode) { }
                public void AppendLiteral(string value) { }
                public void AppendFormatted<T>(T value) { }
            }

            private static Sink Write(int mode, [InterpolatedStringHandlerArgument(nameof(mode))] Handler handler)
                => new Sink(mode, handler);
            public static Sink Run(int value) => {{expression}};
            """);

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("Receiver and argument dependencies require an ordinary method invocation", failure.Message);
        Assert.AreEqual(expected, failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ByRefHandlerArgumentDependency_ReportsAuthoredInterpolation()
    {
        var compilation = Compile("""
            [InterpolatedStringHandler]
            public sealed class Handler
            {
                public Handler(int literalLength, int formattedCount, ref int mode) { }
                public void AppendFormatted(int value) { }
            }

            private static void Write(ref int mode, [InterpolatedStringHandlerArgument(nameof(mode))] Handler handler) { }
            public static void Run(int value) => Write(ref value, $"{value}");
            """);

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains("Handler argument dependencies must be passed by value", failure.Message);
        Assert.AreEqual("$\"{value}\"", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    private static CSharpCompilation Compile(string body, string additionalTypes = "")
    {
        var tree = CSharpSyntaxTree.ParseText($"using System.Runtime.CompilerServices; public static class Fixture {{ {body} }} {additionalTypes}",
            TestMetadataReferences.PreviewParseOptions, "interpolated-handler.cs");
        var compilation = CSharpCompilation.Create("InterpolatedHandler", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return compilation;
    }

    private static Task<Acornima.Ast.Module?> Convert(CSharpCompilation compilation)
        => new AstConverter(compilation.GetTypeByMetadataName("Fixture")!,
            compilation.GetSemanticModel(compilation.SyntaxTrees.Single())).Convert();
}
