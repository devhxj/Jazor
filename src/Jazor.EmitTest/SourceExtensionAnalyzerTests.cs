using Basic.Reference.Assemblies;
using ECMAScript;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Jazor.EmitTest;

[TestClass]
public sealed class SourceExtensionAnalyzerTests
{
    [TestMethod]
    public async Task Analyze_ExtensionBlockOverloads_HaveNoPublicNameCollisions()
    {
        const string source = """
            using ECMAScript;

            [ECMAScriptModule("extensions.mjs")]
            public static class Extensions
            {
                public static int Run(string value) => value.Read(2) + value.Read("ignored") + value.Projected;
                public static int Read() => 1;

                extension(string value)
                {
                    public int Read(int argument) => value.Length + argument;
                    public int Read(string argument) => value.Length + argument.Length;
                    public int Projected => value.Length;
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), path: "extensions.cs");
        var compilation = CSharpCompilation.Create("Extensions", [tree],
            Net110.References.All.Cast<MetadataReference>().Append(
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static error => error.ToString())));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();

        Assert.IsEmpty(diagnostics, string.Join(Environment.NewLine, diagnostics.Select(static diagnostic => diagnostic.ToString())));
    }
}
