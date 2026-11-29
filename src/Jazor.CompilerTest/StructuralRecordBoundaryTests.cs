using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class StructuralRecordBoundaryTests
{
    [TestMethod]
    [DataRow("object? value", "value is Row", "value is Row", false, DisplayName = "Bare type test on nullable input")]
    [DataRow("object? value", "value is Row row", "Row row", false, DisplayName = "Declaration pattern on nullable input")]
    [DataRow("object? value", "value as Row", "value as Row", true, DisplayName = "As cast on nullable input")]
    [DataRow("", "(object?)null as Row", "(object?)null as Row", true, DisplayName = "Explicit null input")]
    [DataRow("", "(object)new OtherRow(1) as Row", "(object)new OtherRow(1) as Row", true, DisplayName = "As cast of same-shaped record")]
    [DataRow("", "(object)new OtherRow(1) is Row { Value: 1 }", "Row { Value: 1 }", false, DisplayName = "Property pattern on same-shaped record")]
    [DataRow("", "(object)new OtherRow(1) is Row(1)", "Row(1)", false, DisplayName = "Positional pattern on same-shaped record")]
    public async Task Convert_NominalRecordChecksReportAuthoredExpression(
        string parameters, string expression, string expectedSource, bool isCast)
    {
        var converter = CreateConverter($"public static object? Run({parameters}) => {expression};");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains("Structural type 'Fixture.Row' uses structural lowering and does not support nominal runtime type checks.", failure.Message);
        Assert.Contains(isCast ? "Use a typed assignment" : "Use a property or positional pattern on a statically typed record", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("structural-record.cs", location.SourceTree!.FilePath);
        Assert.AreEqual(expectedSource, location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_TypedRecordAlternativesAndNominalClassPreserveBehavior()
    {
        var converter = CreateConverter("""
            private static int reads;
            private static Row? Read(Row? row) { reads++; return row; }
            private static bool CheckProperties(Row? row) => Read(row) is { Value: 1 };
            private static bool CheckPosition(Row? row) => Read(row) is Row(1);
            private static Row? CastKnown(Row? row) => Read(row) as Row;
            private static bool CheckNullableStruct(Cell? cell) => cell is Cell { };
            private static bool CheckNullableStructPosition(Cell? cell) => cell is Cell(1);
            private static bool CheckClass(object? value) => value is Nominal;
            private static Nominal? CastClass(object? value) => value as Nominal;
            public static bool Run()
            {
                var row = new Row(1);
                var other = new OtherRow(1);
                var nominal = new Nominal(1);
                Row assigned = row;
                return CheckProperties(assigned) && CheckPosition(assigned) &&
                    !CheckProperties(null) && !CheckPosition(null) &&
                    CastKnown(assigned) is { Value: 1 } && CastKnown(null) is null &&
                    !CheckNullableStruct(null) && CheckNullableStruct(new Cell(1)) &&
                    !CheckNullableStructPosition(null) && CheckNullableStructPosition(new Cell(1)) &&
                    CheckClass(nominal) && !CheckClass(other) && !CheckClass(null) &&
                    CastClass(nominal) == nominal && CastClass(other) is null &&
                    CastClass(null) is null && reads == 6;
            }
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.Contains("instanceof Nominal", script);
        Assert.DoesNotContain("instanceof Row", script);

        var root = Path.Combine(RepositoryTemp.Root, "structural-record-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import { Run } from './app.mjs';
                globalThis.__jazorTest('typed records and nominal classes', () => {
                    if (Run() !== true) throw new Error('Incorrect pattern, cast, or evaluation count');
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AstConverter CreateConverter(string declaration)
    {
        var tree = CSharpSyntaxTree.ParseText($$"""
            public static class Fixture
            {
                public sealed record Row(int Value);
                public sealed record OtherRow(int Value);
                public readonly record struct Cell(int Value);
                public sealed class Nominal
                {
                    public Nominal(int value) { Value = value; }
                    public int Value { get; }
                }
                {{declaration}}
            }
            """, TestMetadataReferences.PreviewParseOptions, "structural-record.cs");
        var compilation = CSharpCompilation.Create("StructuralRecord", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));
    }
}
