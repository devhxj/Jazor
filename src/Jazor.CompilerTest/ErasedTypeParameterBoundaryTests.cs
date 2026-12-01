using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ErasedTypeParameterBoundaryTests
{
    [TestMethod]
    [DataRow("object value", "value is T", "value is T", "", "type test", DisplayName = "Unconstrained type test")]
    [DataRow("object value", "value is T bound", "T bound", "where T : class", "type test", DisplayName = "Declaration pattern with class constraint")]
    [DataRow("object value", "value as T", "value as T", "where T : class", "cast", DisplayName = "Cast with class constraint")]
    [DataRow("string value", "(object)value as T", "(object)value as T", "where T : class", "cast", DisplayName = "Concrete source cannot prove arbitrary target")]
    [DataRow("Holder value", "value is { Item: T bound }", "T bound", "", "type test", DisplayName = "Nested property pattern has an independent input")]
    public async Task Convert_UnprovenTypeParameterCompatibilityReportsAuthoredUse(
        string parameters, string expression, string authored, string constraint, string action)
    {
        var converter = CreateConverter($"public sealed class Holder {{ public object Item {{ get; }} }} public static object? Run<T>({parameters}) {constraint} => {expression};");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains($"Cannot prove generic {action} from 'object' to erased type parameter 'T'.", failure.Message);
        Assert.Contains("statically assignable to 'T'", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("erased-type-parameter.cs", location.SourceTree!.FilePath);
        Assert.AreEqual(authored, location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow("string", DisplayName = "Concrete call with matching type argument")]
    [DataRow("Fixture.Other", DisplayName = "Concrete call with mismatching type argument")]
    public async Task Convert_ConcreteCallsDoNotResolveGenericCast(string typeArgument)
    {
        var converter = CreateConverter($$"""
            public sealed class Other { }
            private static T? Test<T>(object value) where T : class => value as T;
            public static object? Run() => Test<{{typeArgument}}>("example");
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains("Cannot prove generic cast from 'object' to erased type parameter 'T'.", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("erased-type-parameter.cs", location.SourceTree!.FilePath);
        Assert.AreEqual("value as T", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ProvenTypeParameterChecksPreserveValuesAndEvaluation()
    {
        var converter = CreateConverter("""
            private static int reads;
            private static T Read<T>(T value) { reads++; return value; }
            private static bool Exact<T>(T value) => Read(value) is T;
            private static bool ValueOnly<T>(T value) where T : struct => Read(value) is T;
            private static T Capture<T>(T value, T fallback) => (object?)Read(value) is T captured ? captured : fallback;
            private static bool Constrained<T, U>(U value) where T : class where U : T => (object?)Read(value) is T;
            private static T? Cast<T, U>(U value) where T : class where U : T => (object?)Read(value) as T;
            private static T? Forward<T>(T? value) where T : class => Read(value) as T;
            private static bool NullTest<T>() => (object?)null is T;
            private static bool DefaultTest<T>() => default(string) is T;
            private sealed class Holder<T> where T : class
            {
                public T Value = default!;
                public Holder(T value) { Value = value; }
            }
            private static bool Nested<T>(T value) where T : class => new Holder<T>(value) is { Value: T };
            private static T? CastNull<T>() where T : class => (object?)null as T;
            public static bool Run() =>
                Exact(0) && !Exact<string?>(null) && ValueOnly(false) &&
                Capture("match", "fallback") == "match" && Capture<string?>(null, "fallback") == "fallback" &&
                Constrained<object, string>("match") && !Constrained<object, string?>(null) &&
                Cast<object, string>("match") == "match" && Cast<object, string?>(null) is null &&
                Forward("forwarded") == "forwarded" && Forward<string>(null) is null &&
                !NullTest<int>() && !NullTest<string>() && !DefaultTest<string>() &&
                Nested("value") && !Nested<string>(null) && CastNull<string>() is null && reads == 11;
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.DoesNotContain("instanceof T", script);

        var root = Path.Combine(RepositoryTemp.Root, "erased-type-parameter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import { Run } from './app.mjs';
                globalThis.__jazorTest('erased type parameter checks', () => {
                    if (Run() !== true) throw new Error('Incorrect generic match, cast, or evaluation count');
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
                {{declaration}}
            }
            """, TestMetadataReferences.PreviewParseOptions, "erased-type-parameter.cs");
        var compilation = CSharpCompilation.Create("ErasedTypeParameter", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));
    }
}
