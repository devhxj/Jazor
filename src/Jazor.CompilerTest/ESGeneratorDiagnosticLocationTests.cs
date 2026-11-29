using Jazor.ComplierTest;
using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ESGeneratorDiagnosticLocationTests
{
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
    public void ModuleGenerationFailure_WithoutSourceLocation_PointsToModuleDeclaration()
    {
        var entry = Parse("using ECMAScript; [ECMAScriptModule(\"m.mjs\")] public static class App { public struct Unsupported {} }", "App.cs");

        var diagnostic = RunGenerator(entry);

        Assert.AreSame(entry, diagnostic.Location.SourceTree);
        Assert.AreEqual(entry.GetRoot().ChildNodes().Last().Span, diagnostic.Location.SourceSpan);
        StringAssert.Contains(diagnostic.GetMessage(), "does not support NamedType:Unsupported", StringComparison.Ordinal);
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
