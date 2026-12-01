using Acornima;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class GenericDefaultAndConstructionBoundaryTests
{
    [TestMethod]
    [DataRow("public static string Run() => Create<string>(); public static T Create<T>() => default;", "default")]
    [DataRow("public static int Run() => Create<int>(); public static T Create<T>() where T : struct => default(T);", "default(T)")]
    [DataRow("public static T Create<T>() where T : IDisposable => default(T);", "default(T)")]
    [DataRow("public static T Create<T, U>() where T : U where U : class => default(T);", "default(T)")]
    [DataRow("public static int? Run() => Create<int?>(); public static T Create<T>() => default(T);", "default(T)")]
    public async Task UnknownDefault_ReportsAuthoredExpressionAndExplicitValueAlternative(string members, string expression)
    {
        await AssertBoundaryFailure(members, expression, "Pass an explicit default value from the caller", OperationKind.DefaultValue);
    }

    [TestMethod]
    [DataRow("public static int Run() => Create<int>();")]
    [DataRow("public static Widget Run() => Create<Widget>();")]
    [DataRow("public static T Run<T>() where T : new() => Create<T>();")]
    public async Task ConstructorConstraint_ReportsAuthoredCreationAndTypedFactoryAlternative(string caller)
    {
        await AssertBoundaryFailure(caller + " public static T Create<T>() where T : new() => new T();",
            "new T()", "Pass a typed factory (Func<T>)", OperationKind.TypeParameterObjectCreation);
    }

    [TestMethod]
    [DataRow("public static T? Run<T>() where T : class => default(T);", "return null;")]
    [DataRow("public static T? Run<T>() where T : class? => default;", "return null;")]
    [DataRow("public static T? Run<T>() where T : Widget => default(T);", "return null;")]
    [DataRow("public static T? Run<T, U>() where T : U where U : Widget => default(T);", "return null;")]
    [DataRow("public static T? Run<T>() where T : struct => default(T?);", "return null;")]
    [DataRow("public static T? Run<T>() where T : class => Inner<T>(); public static T? Inner<T>() where T : class => default(T);", "return Inner();")]
    public async Task ProvenDefault_UsesClrNullRepresentation(string members, string expected)
    {
        var module = await CreateConverter(members).Convert();

        Assert.IsNotNull(module);
        StringAssert.Contains(module.ToKnRECMAScript(), expected, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task PrivateGenericDefaults_UseClosedTypesAndForwardFactories()
    {
        await VerifyRuntimeDefaults("""
            private static T Value<T>() => default;
            private static T Forward<T>() => Value<T>();
            private static T StructValue<T>() where T : struct => default(T);
            public static int Run()
            {
                return Forward<string>() == null && Forward<int?>() == null &&
                    !Value<bool>() && Value<int>() == 0 && StructValue<long>() == 0L ? 1 : 0;
            }
            """, 1);
    }

    [TestMethod]
    public async Task RuntimeWitnesses_FollowOptionalArguments()
    {
        await VerifyRuntimeDefaults("""
            private static T Add<T>(T left, T right, bool useDefault = true)
                where T : IAdditionOperators<T, T, T> =>
                checked(left + (useDefault ? default(T) : right));
            public static int Run()
            {
                var order = 0;
                var omitted = Add(right: order = 2, left: order = order * 10 + 3);
                return omitted == 23 && order == 23 ? Add(3, 4, false) : -1;
            }
            """, 7);
    }

    [TestMethod]
    public async Task RuntimeWitnesses_OpenArrayTypeReportsClosedCallRequirement()
    {
        await AssertBoundaryFailure("""
            private static T Create<T>() => default(T);
            public static T[] Run<T>() => Create<T[]>();
            """, "Create<T[]>()", "require a closed type argument", OperationKind.Invocation);
    }

    [TestMethod]
    public async Task RuntimeWitnesses_ClosedFloatingPointAdditionsUseTheirDeclaredPrecision()
    {
        await VerifyRuntimeDefaults("""
            private static T Add<T>(T left, T right) where T : IAdditionOperators<T, T, T> => left + right;
            public static int Run() => Add(16777216f, 1f) == 16777216f &&
                Add(16777216d, 1d) == 16777217d ? 1 : 0;
            """, 1);
    }

    [TestMethod]
    public async Task PrivateGenericDefault_OptionalValueSupportsClosedAndForwardedCalls()
    {
        await VerifyRuntimeDefaults("""
            private static T Pick<T>(T value = default(T)) => value;
            private static T Forward<T>() => Pick<T>();
            public static int Run() =>
                Pick<int>() == 0 && Pick(7) == 7 && !Forward<bool>() && Forward<string>() == null ? 1 : 0;
            """, 1);
    }

    [TestMethod]
    public async Task PrivateGenericDefault_PartialImplementationUsesWitness()
    {
        await VerifyRuntimeDefaults("""
            private static partial T Pick<T>(T value, bool useDefault = true);
            private static partial T Pick<T>(T implementationValue, bool implementationDefault) =>
                implementationDefault ? default(T) : implementationValue;
            public static int Run() => !Pick(true) && Pick(3) == 0 && Pick(3, false) == 3 ? 1 : 0;
            """, 1);
    }

    [TestMethod]
    public async Task PrivateGenericDefault_MethodGroupReportsAuthoredReference()
    {
        await AssertBoundaryFailure(
            "private static T Create<T>() => default(T); public static Func<int> Run() => Create<int>;",
            "Create<int>", "require a direct call", OperationKind.MethodReference);
    }

    [TestMethod]
    public async Task TypedFactoryAndExplicitDefaults_PreserveForwardingAndConstructionSideEffects()
    {
        await VerifyRuntimeDefaults("""
            private static int count;
            public class Counter
            {
                public Counter() { count++; }
            }
            private static T Construct<T>(Func<T> factory) => factory();
            private static T Forward<T>(Func<T> factory) => Construct(factory);
            private static T Choose<T>(T value) => value;
            private static T? ReferenceDefault<T>() where T : class => default;
            private static T? NullableDefault<T>() where T : struct => default(T?);
            public static int Run()
            {
                count = 0;
                var unused = Forward(() => new Counter());
                var number = Forward(() => ++count);
                var explicitDefault = Choose(default(int));
                return ReferenceDefault<Counter>() == null && NullableDefault<int>() == null
                    ? count * 100 + number * 10 + explicitDefault : -1;
            }
            """, 220);
    }

    private static async Task VerifyRuntimeDefaults(string members, int expectedResult)
    {
        var compilation = CreateCompilation(members);
        using var dll = new MemoryStream();
        var emit = compilation.Emit(dll);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(dll.ToArray());
        var expected = (int)assembly.GetType("M")!.GetMethod("Run")!.Invoke(null, null)!;
        Assert.AreEqual(expectedResult, expected);

        var module = await CreateConverter(compilation).Convert();
        Assert.IsNotNull(module);
        var root = Path.Combine(RepositoryTemp.Root, "generic-runtime-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var testPath = Path.Combine(root, "generic-defaults.test.mjs");
            await System.IO.File.WriteAllTextAsync(Path.Combine(root, "generic-defaults.mjs"), module.ToKnRECMAScript());
            await System.IO.File.WriteAllTextAsync(testPath, $$"""
                import { Run } from "./generic-defaults.mjs";

                globalThis.__jazorTest("generic runtime behavior matches CLR", () => {
                    const actual = Run();
                    if (actual !== {{expected}})
                        throw new Error(`expected {{expected}}, got ${actual}`);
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

    private static async Task AssertBoundaryFailure(string members, string expression, string message, OperationKind kind)
    {
        var converter = CreateConverter(members);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());

        Assert.AreEqual(kind, failure.Kind);
        Assert.AreEqual("generic-runtime-data.cs", failure.SourceLocation.SourceTree?.FilePath);
        Assert.AreEqual(expression, failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
        StringAssert.Contains(failure.Message, message, StringComparison.Ordinal);
    }

    private static AstConverter CreateConverter(string members) => CreateConverter(CreateCompilation(members));

    private static AstConverter CreateConverter(CSharpCompilation compilation) =>
        new(compilation.GetTypeByMetadataName("M")!, compilation.GetSemanticModel(compilation.SyntaxTrees.Single()));

    private static CSharpCompilation CreateCompilation(string members)
    {
        var tree = CSharpSyntaxTree.ParseText($$"""
            #nullable enable
            using System;
            using System.Numerics;
            public class Widget { }
            public static partial class M { {{members}} }
            """, TestMetadataReferences.PreviewParseOptions, "generic-runtime-data.cs");
        var compilation = CSharpCompilation.Create("GenericRuntimeData", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return compilation;
    }
}
