using Jazor.ComplierTest;
using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ESGeneratorDiagnosticLocationTests
{
    [TestMethod]
    public void ModuleGeneration_InvalidOutputPathReportsItsDeclarationAndKeepsOtherModules()
    {
        var invalid = Parse("""
            using ECMAScript;
            [ECMAScriptModule("../invalid.mjs")]
            public static class InvalidPath { public static int Run() => 1; }
            """, "InvalidPath.cs");
        var valid = Parse("""
            using ECMAScript;
            [ECMAScriptModule("valid.mjs")]
            public static class ValidPath { public static int Run() => 2; }
            """, "ValidPath.cs");
        var compilation = CSharpCompilation.Create("ModulePaths", [invalid, valid],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = CSharpGeneratorDriver.Create(new ESGenerator().AsSourceGenerator())
            .RunGenerators(compilation).GetRunResult();

        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("JAZORG001", diagnostic.Id);
        Assert.AreSame(invalid, diagnostic.Location.SourceTree);
        Assert.Contains("cannot escape the output directory", diagnostic.GetMessage());
        Assert.Contains("../invalid.mjs", invalid.GetText().ToString(diagnostic.Location.SourceSpan));
        var generated = result.GeneratedTrees.Single().GetText().ToString();
        Assert.Contains("valid.mjs", generated);
        Assert.DoesNotContain("InvalidPath", generated);
    }

    [TestMethod]
    [DataRow("public static object Run(dynamic x) => x.Value;", "x.Value", "Dynamic member references")]
    [DataRow("private static int value; public static ref int Run() => ref value;", "Run", "Source ref returns")]
    public void ModuleGenerationFailure_PointsToAuthoredSourceInAnotherPart(
        string member, string expectedSpan, string expectedMessage)
    {
        var entry = Parse("using ECMAScript; [ECMAScriptModule(\"m.mjs\")] public static partial class App {}", "App.cs");
        var implementation = Parse("public static partial class App { " + member + " }", "App.Members.cs");

        var diagnostic = RunGenerator(entry, implementation);

        Assert.AreSame(implementation, diagnostic.Location.SourceTree);
        Assert.AreEqual(expectedSpan, implementation.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), expectedMessage, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("public struct Value { public int Number; public Value(int number) => Number = number; public void Reset() => Number = 0; }",
        "public static int Run() => new Value(2).Number;", "requires value copies and zero initialization")]
    [DataRow("public struct Value { public int[] Numbers; }",
        "public static int Run() { Value[] values = new Value[1]; return values.Length; }",
        "requires value copies and zero initialization")]
    [DataRow("public ref struct Value { public ref int Number; public Value(ref int number) => Number = ref number; }",
        "public static int Run() { int number = 1; Value value = new(ref number); Value copy = value; return Read(copy); } private static int Read(Value value) => value.Number;",
        "requires value copies and a by-reference storage-location protocol")]
    public void ModuleGenerationFailure_PointsToUnsupportedStructDeclaration(
        string declaration, string use, string expectedMessage)
    {
        var entry = Parse("using ECMAScript; [ECMAScriptModule(\"m.mjs\")] public static partial class App {}",
            "App.cs");
        var implementation = Parse("public static partial class App { " + declaration + use + " }", "App.Values.cs");

        var diagnostic = RunGenerator(entry, implementation);

        Assert.AreSame(implementation, diagnostic.Location.SourceTree);
        Assert.AreEqual("Value", implementation.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), expectedMessage, StringComparison.Ordinal);
    }

    [TestMethod]
    public void ModuleGenerationFailure_KeepsIndependentCatalogModuleAndPointsToConstrainedCall()
    {
        var ready = Parse("""
            using ECMAScript;
            [ECMAScriptModule("ready.mjs")]
            public static class Ready
            {
                public static int Read() => 41 + 1;
            }
            """, "Ready.cs");
        var entry = Parse("""
            using ECMAScript;
            [ECMAScriptModule("unsupported.mjs")]
            public static partial class Unsupported { }
            """, "Unsupported.cs");
        var body = Parse("""
            using System.Numerics;
            public static partial class Unsupported
            {
                public static T Run<T>(T left, T right)
                    where T : IAdditionOperators<T, T, T> => left + right;
            }
            """, "Unsupported.Body.cs");
        var references = TestMetadataReferences.Net11.Add(
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create("IndependentModules", [ready, entry, body], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        var result = CSharpGeneratorDriver.Create([new ESGenerator().AsSourceGenerator()],
                parseOptions: TestMetadataReferences.PreviewParseOptions)
            .RunGenerators(compilation).GetRunResult();

        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("JAZORG001", diagnostic.Id);
        Assert.AreSame(body, diagnostic.Location.SourceTree);
        Assert.AreEqual("left + right", body.GetText().ToString(diagnostic.Location.SourceSpan));
        StringAssert.Contains(diagnostic.GetMessage(), "requires a concrete generic runtime implementation", StringComparison.Ordinal);
        var catalog = result.GeneratedTrees.Single().GetText().ToString();
        StringAssert.Contains(catalog, "ready.mjs", StringComparison.Ordinal);
        Assert.DoesNotContain("unsupported.mjs", catalog);
    }

    [TestMethod]
    public void SharedSourceClass_ReportsBothModuleDeclarations()
    {
        var first = Parse("""
            using ECMAScript;
            [ECMAScriptModule("first.mjs")]
            public static class First { public static int Read() => new Shared().Value; }
            """, "First.cs");
        var second = Parse("""
            using ECMAScript;
            [ECMAScriptModule("second.mjs")]
            public static class Second { public static int Read() => new Shared().Value; }
            """, "Second.cs");
        var shared = Parse("public sealed class Shared { public int Value = 42; }", "Shared.cs");
        var references = TestMetadataReferences.Net11.Add(
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create("SharedSource", [first, second, shared], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        var result = CSharpGeneratorDriver.Create([new ESGenerator().AsSourceGenerator()],
                parseOptions: TestMetadataReferences.PreviewParseOptions)
            .RunGenerators(compilation).GetRunResult();

        Assert.IsEmpty(result.GeneratedTrees);
        Assert.HasCount(2, result.Diagnostics);
        foreach (var tree in new[] { first, second })
        {
            var diagnostic = result.Diagnostics.Single(diagnostic => diagnostic.Location.SourceTree == tree);
            Assert.AreEqual("JAZORG001", diagnostic.Id);
            Assert.AreEqual(tree.GetRoot().DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Single().Span,
                diagnostic.Location.SourceSpan);
            StringAssert.Contains(diagnostic.GetMessage(), "Source class 'Shared' is shared by generated modules");
        }
    }

    private static SyntaxTree Parse(string source, string path) =>
        CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path);

    private static Diagnostic RunGenerator(params SyntaxTree[] trees)
    {
        var references = TestMetadataReferences.Net11.Add(
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create("DiagnosticSource", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var inputErrors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.HasCount(0, inputErrors, string.Join(Environment.NewLine, inputErrors.AsEnumerable()));

        var result = CSharpGeneratorDriver.Create([new ESGenerator().AsSourceGenerator()],
                parseOptions: TestMetadataReferences.PreviewParseOptions)
            .RunGenerators(compilation).GetRunResult();

        Assert.HasCount(0, result.GeneratedTrees);
        Assert.HasCount(1, result.Diagnostics);
        var diagnostic = result.Diagnostics.Single();
        Assert.AreEqual("JAZORG001", diagnostic.Id);
        return diagnostic;
    }
}
