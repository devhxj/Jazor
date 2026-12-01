using Basic.Reference.Assemblies;
using ECMAScript;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Jazor.EmitTest;

[TestClass]
public sealed class RecordEqualityAnalyzerTests
{
    [TestMethod]
    public async Task Analyze_AuthoredRecordEquals_ReportsGeneratedOperatorOnly()
    {
        const string source = """
            using System;
            using ECMAScript;
            [ECMAScriptModule("records.mjs")]
            public static class Records
            {
                public sealed record Item(int Value)
                {
                    public bool Equals(Item? other) => other is not null && Value < other.Value;
                }
                public static bool Direct(Item left, Item right) => left.Equals(right);
                public static Func<Item?, bool> Bound(Item left) => left.Equals;
                public record Open(int Value);
                public sealed record Leaf(int Value);
                public sealed record Envelope(Leaf? Item);
                public static bool Exact() => new Open(1) == new Open(1);
                public static bool Nested(Envelope left, Envelope right) => left == right;
                public static bool Generated(Item left, Item right) => left == right;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "records.cs");
        var compilation = CSharpCompilation.Create("Records", [tree],
            Net110.References.All.Cast<MetadataReference>().Append(
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.AsEnumerable()));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();

        Assert.HasCount(1, diagnostics, string.Join(Environment.NewLine, diagnostics.AsEnumerable()));
        var diagnostic = diagnostics.Single();
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.AreEqual("left == right", tree.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.AreEqual(source.LastIndexOf("left == right", StringComparison.Ordinal), diagnostic.Location.SourceSpan.Start);
    }

    [TestMethod]
    public async Task Analyze_NullableBoxedRecordMethod_ReportsBoundInterfaceCalls()
    {
        const string source = """
            using ECMAScript;

            [ECMAScriptModule("records.mjs")]
            public static class Records
            {
                public interface IReader { int Read(); }
                public readonly record struct Reader(int Value) : IReader
                {
                    public int Read() => Value;
                }

                public static int Direct(Reader? row) => ((IReader)row).Read();
                public static int Conditional(Reader? row) => ((IReader)row)?.Read() ?? 0;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "records.cs");
        var compilation = CSharpCompilation.Create("Records", [tree],
            Net110.References.All.Cast<MetadataReference>().Append(
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.AsEnumerable()));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();
        var useSiteDiagnostics = diagnostics.Where(diagnostic => diagnostic.Id == "JAZOR001" &&
            diagnostic.GetMessage().Contains("Reader.Read()", StringComparison.Ordinal)).ToArray();

        CollectionAssert.AreEquivalent(new[] { "((IReader)row).Read()", ".Read()" },
            useSiteDiagnostics.Select(diagnostic => tree.GetText().ToString(diagnostic.Location.SourceSpan)).ToArray());
    }
}
