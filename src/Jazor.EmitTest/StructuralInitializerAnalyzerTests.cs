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
    public async Task Analyze_RecordEquality_AcceptsExactScalarsAndReportsOpenOperands()
    {
        var diagnostic = await GetSingleDiagnostic("""
            using ECMAScript;
            [ECMAScriptModule("values.mjs")]
            public static class Values
            {
                public record Open(int Value);
                public sealed record Scalar(string? Text, double Number);
                public static bool Run(Scalar left, Scalar right) =>
                    left == right && left != null && left.Equals(right) && new Open(1) == new Open(1);
                public static bool Unproved(Open left, Open right) => left == right;
            }
            """);
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.Contains("Open.operator ==", diagnostic.GetMessage());
        Assert.AreEqual("left == right", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
        Assert.Contains("Unproved", diagnostic.Location.SourceTree.GetText().Lines[
            diagnostic.Location.GetLineSpan().StartLinePosition.Line].ToString());
    }

    [TestMethod]
    public async Task Analyze_RecordStaticFields_ReportsOnlyRuntimeStorage()
    {
        var diagnostic = await GetSingleDiagnostic("""
            using ECMAScript;
            public sealed record Limits
            {
                public const int Step = 5;
                public static readonly int Cached = Step;
            }
            [ECMAScriptModule("limits.mjs")]
            public static class Reader
            {
                public static int Read() => Limits.Step + Limits.Cached;
            }
            """);
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.AreEqual("Limits.Cached", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    [DataRow("System.Func<Row, Row, bool>", "EqualityComparer<Row>.Default.Equals", "EqualityComparer<T>.Equals(T, T)")]
    [DataRow("System.Func<Row, int>", "comparer.GetHashCode", "IEqualityComparer<T>.GetHashCode(T)")]
    [DataRow("bool", "EqualityComparer<Cell?>.Default.Equals(left, right)", "EqualityComparer<T>.Equals(T, T)")]
    [DataRow("bool", "System.Nullable.Equals(left, right)", "System.Nullable.Equals<T>(T?, T?)")]
    [DataRow("System.Func<Row, Row, bool>", "object.Equals", "object.Equals(object, object)")]
    public async Task Analyze_RecordEquality_ReportsAuthoredUse(string resultType, string expression, string member)
    {
        var diagnostic = await GetSingleDiagnostic($$"""
            using System.Collections.Generic;
            using ECMAScript;
            [ECMAScriptModule("rows.mjs")]
            public static class Rows
            {
                public sealed record Row(int Value);
                public readonly record struct Cell(int Value);
                public static {{resultType}} Run(IEqualityComparer<Row> comparer, Cell? left, Cell? right) => {{expression}};
            }
            """);
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.Contains(member, diagnostic.GetMessage());
        Assert.AreEqual(expression, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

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
        var diagnostic = await GetSingleDiagnostic(source);
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.AreEqual("bag.Add(key, 2)", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    public async Task Analyze_CustomRecordGetter_ReportsOnlyTheExecutableProperty()
    {
        var diagnostic = await GetSingleDiagnostic("""
            using ECMAScript;
            public sealed record Options(int Id)
            {
                public int Next { get => ++field; }
            }
            [ECMAScriptModule("options.mjs")]
            public static class Reader
            {
                public static int Read(Options row) => row.Id + row.Next;
            }
            """);
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.AreEqual("row.Next", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    [DataRow("return ((IReader)row).Read();", "((IReader)row).Read()")]
    [DataRow("System.Func<int> f = ((IReader)row).Read; return f();", "((IReader)row).Read")]
    public async Task Analyze_RecordMethodThroughInterface_ReportsAuthoredUse(string body, string expectedSource)
    {
        var diagnostic = await GetSingleDiagnostic($$"""
            using ECMAScript;
            [ECMAScriptModule("reader.mjs")]
            public static class Reader
            {
                public interface IReader { int Read(); }
                public sealed record Row(int Value) : IReader { public int Read() => Value; }
                public static int Run(Row row) { {{body}} }
            }
            """);
        Assert.AreEqual("JAZOR001", diagnostic.Id);
        Assert.Contains("Row.Read()", diagnostic.GetMessage());
        Assert.AreEqual(expectedSource, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
    }

    private static async Task<Diagnostic> GetSingleDiagnostic(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: "fixture.cs");
        var compilation = CSharpCompilation.Create("Fixture", [tree],
            Net110.References.All.Cast<MetadataReference>().Concat([
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Number).Assembly.Location)
            ]), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();
        return Assert.ContainsSingle(diagnostics, string.Join(Environment.NewLine, diagnostics));
    }
}
