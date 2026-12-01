using Basic.Reference.Assemblies;
using ECMAScript;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Jazor.EmitTest;

[TestClass]
public sealed class PropertyPathAnalyzerTests
{
    [TestMethod]
    public async Task Analyze_ConstructorSelectors_ReportInvalidValuesAndIndirectReadsOnly()
    {
        const string source = """
            #nullable enable
            using System;
            using ECMAScript;

            [ECMAScriptAttribute]
            public class Host<T>
            {
                public extern Host([ECMAScriptPropertyPath(true)] Func<Row, T> key, T value);
                public extern Host([ECMAScriptPropertyPath(true, IndirectRead = true)] Func<Row, T> key, T value, bool read);
            }

            public sealed record Row(string Name,
                [property: ECMAScriptRequiredRead] string Required,
                [property: ECMAScriptOptional] string? Optional);

            [ECMAScriptModule("paths.mjs")]
            public static class Paths
            {
                public static void Apply(string? candidate)
                {
                    _ = new Host<string>(row => row.Name, candidate);
                    _ = new Host<string>(row => row.Required, "value", true);
                    _ = new Host<string?>(row => row.Optional, candidate, true);
                    _ = new Host<string>(row => row.Name, candidate!);
                    _ = new Host<string?>(row => row.Optional, candidate);
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "paths.cs");
        var compilation = CSharpCompilation.Create("Paths", [tree],
            Net110.References.All.Cast<MetadataReference>().Concat([
                MetadataReference.CreateFromFile(typeof(ECMAScriptAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)
            ]),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.AsEnumerable()));

        var diagnostics = (await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync())
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start).ToArray();

        Assert.HasCount(3, diagnostics, string.Join(Environment.NewLine, diagnostics.AsEnumerable()));
        var expected = new[]
        {
            ("row => row.Name", "The property 'Name' requires a non-null value."),
            ("row => row.Required", "Read 'Required' directly so the JavaScript property can be checked for presence."),
            ("row => row.Optional", "Read optional property 'Optional' directly so an undefined value can be projected as null.")
        };

        for (var index = 0; index < diagnostics.Length; index++)
        {
            var diagnostic = diagnostics[index];
            var (selector, message) = expected[index];
            Assert.AreEqual("JAZOR008", diagnostic.Id);
            Assert.AreSame(tree, diagnostic.Location.SourceTree);
            Assert.AreEqual(source.IndexOf(selector, StringComparison.Ordinal), diagnostic.Location.SourceSpan.Start);
            Assert.AreEqual(selector, tree.GetText().ToString(diagnostic.Location.SourceSpan));
            Assert.AreEqual(message, diagnostic.GetMessage());
        }
    }
}
