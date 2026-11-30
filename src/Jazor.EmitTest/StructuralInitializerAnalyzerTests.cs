using Basic.Reference.Assemblies;
using ECMAScript;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Jazor.EmitTest;

[TestClass]
public sealed class StructuralInitializerAnalyzerTests
{
    [TestMethod]
    public async Task Analyze_NumberKeyAdd_AcceptsInitializerAndDiagnosesDirectCall()
    {
        const string source = """
            using System.Collections;
            using ECMAScript;
            public sealed record Bag : IEnumerable
            {
                public void Add(Number key, int value) { }
                public IEnumerator GetEnumerator() => null!;
            }
            [ECMAScriptModule("keys.mjs")]
            public static class Keys
            {
                public static Bag Build(Number key)
                {
                    var bag = new Bag { { key, 1 } };
                    bag.Add(key, 2);
                    return bag;
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "Keys.cs");
        var compilation = CSharpCompilation.Create("Keys", [tree],
            Net110.References.All.Cast<MetadataReference>().Concat([
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Number).Assembly.Location)
            ]), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();
        var diagnostic = Assert.ContainsSingle(diagnostics, string.Join(Environment.NewLine, diagnostics));
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.AreEqual("bag.Add(key, 2)", tree.GetText().ToString(diagnostic.Location.SourceSpan));
    }
}
