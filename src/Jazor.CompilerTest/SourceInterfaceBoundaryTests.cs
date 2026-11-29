using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class SourceInterfaceBoundaryTests
{
    [TestMethod]
    [DataRow("value is I", "object value", null, DisplayName = "Object parameter")]
    [DataRow("value as I", "object value", null, DisplayName = "As cast from object")]
    [DataRow("value is I", "Unsealed value", null, DisplayName = "Unsealed class may have implementing subclasses")]
    [DataRow("I bound", "object value", "return value is I bound;", DisplayName = "Declaration pattern from object")]
    [DataRow("local is I", "object value", "object local = new Match(); var result = false; while (again) { result = local is I; local = new Other(); } return result;", DisplayName = "Write on an earlier loop iteration")]
    [DataRow("local is I", "object value", "object local = new Match(); void Replace() => local = new Other(); Replace(); return local is I;", DisplayName = "Write in local function")]
    [DataRow("I", "object value", "return new Container(value) is { Inner: I };", DisplayName = "Nested property pattern")]
    [DataRow("local is I", "object value", "object local = new Match(); Replace(ref local); return local is I;", DisplayName = "Write through ref argument")]
    [DataRow("local is I", "object value", "object? local = null; local ??= value; return local is I;", DisplayName = "Null-coalescing assignment")]
    public async Task Convert_UnknownInterfaceCompatibilityReportsAuthoredCheck(string expression, string parameter, string? body)
    {
        var declaration = body is null
            ? $"public static object Run({parameter}) => {expression};"
            : $"public static bool Run({parameter}, bool again) {{ {body} }}";
        var converter = CreateConverter(declaration);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(failure.Message, "Cannot prove interface compatibility");
        StringAssert.Contains(failure.Message, "Fixture.I");
        StringAssert.Contains(failure.Message, parameter.Split(' ')[0]);
        StringAssert.Contains(failure.Message, "statically typed value");
        Assert.AreEqual("source-interface.cs", failure.SourceLocation.SourceTree!.FilePath);
        Assert.AreEqual(expression, failure.SourceLocation.SourceTree.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("(object)new GenericProducer<T>() is ISource<string>", "ISource<string>", DisplayName = "Open implementation interface")]
    [DataRow("(object)new Producer() is ISource<T>", "ISource<T>", DisplayName = "Open target interface")]
    [DataRow("(object)new Producer() as ISource<T>", "ISource<T>?", DisplayName = "Open cast target interface")]
    public async Task Convert_InterfaceCompatibilityDependingOnTypeArgumentsReportsAuthoredCheck(string expression, string target)
    {
        var converter = CreateConverter($"public static object? Run<T>() => {expression};");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains($"Cannot prove interface compatibility from 'object' to 'Fixture.{target}'", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(expression, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ProvenInterfaceChecksPreserveValuesAndEvaluation()
    {
        const string declaration = """
            private static int count;
            private static Match? Read(Match? value) { count++; return value; }
            private static Other ReadOther() { count++; return new Other(); }
            private static int ReadInt() { count++; return 1; }
            private static bool Matches<T>(T value) where T : I => value is I;
            private static bool MatchesAfterNarrowing(object value) => value is Match and I;
            public static bool Run()
            {
                var value = new Match();
                object boxed = Read(value);
                return boxed is I && (object)Read(value) as I == value &&
                    (object)Read(null) as I == null &&
                    !((object)ReadOther() is I) && (object)ReadOther() as I == null &&
                    ((object)new Match() is I bound && bound != value) &&
                    Matches(value) && MatchesAfterNarrowing(value) && !MatchesAfterNarrowing(new Other()) &&
                    !((object)ReadInt() is I) &&
                    (object)new Producer() is ISource<object> && count == 6;
            }
            """;
        var converter = CreateConverter(declaration);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.DoesNotContain("instanceof I", script, StringComparison.Ordinal);
        Assert.DoesNotContain("class I ", script, StringComparison.Ordinal);
        var root = Path.Combine(RepositoryTemp.Root, "source-interface-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import { Run } from './app.mjs';
                globalThis.__jazorTest('source interface checks', () => {
                    if (Run() !== true) throw new Error('Incorrect interface check or evaluation count');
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
                public interface I { }
                public interface ISource<out T> { }
                public sealed class Producer : ISource<string> { }
                public sealed class GenericProducer<T> : ISource<T> { }
                public sealed class Match : I { }
                public sealed class Other { }
                public class Unsealed { }
                public sealed class Container(object inner) { public object Inner { get; } = inner; }
                private static void Replace(ref object value) => value = new Other();
                {{declaration}}
            }
            """, TestMetadataReferences.PreviewParseOptions, "source-interface.cs");
        var compilation = CSharpCompilation.Create("SourceInterface", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));
    }
}
