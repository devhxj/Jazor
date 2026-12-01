using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class GenericRuntimeWitnessCoverageTests
{
    [TestMethod]
    public void OpenTypeDetection_HandlesArrayElementsAndLeavesPointerTypesUnsupported()
    {
        var compilation = Compile("""
            public static class Fixture
            {
                public static unsafe void Shapes<T>(T[][] open, int[][] closed, T* pointer) where T : unmanaged { }
            }
            """);
        var (open, closed, pointer) = (Method(compilation, "Shapes").Parameters[0].Type,
            Method(compilation, "Shapes").Parameters[1].Type, Method(compilation, "Shapes").Parameters[2].Type);

        Assert.IsTrue(GenericRuntimeWitness.ContainsOpenType(open));
        Assert.IsFalse(GenericRuntimeWitness.ContainsOpenType(closed));
        Assert.IsInstanceOfType<IPointerTypeSymbol>(pointer);
        Assert.IsFalse(GenericRuntimeWitness.ContainsOpenType(pointer));
    }

    [TestMethod]
    public void BoxingWitness_IgnoresOtherTypeParametersAndCallsWithoutSourceBodies()
    {
        var compilation = Compile("""
            using System;
            public static class Fixture
            {
                private static object Box<T>(T value) => (object)value;
                private static extern object External<T>(T value);
                public static object BoxClosed<T>(T value) => Box(1);
                public static object BoxOpen<T>(T value) => Box(value);
                public static object Metadata<T>(T value) => Array.Empty<T>();
                public static object ForwardExternal<T>(T value) => External(value);
                public static object First<T, U>(T first, U second) => Box(second);
            }
            """);
        var witness = new GenericRuntimeWitness(compilation, compilation.GetTypeByMetadataName("Fixture")!);
        var metadataMethod = compilation.GetTypeByMetadataName("System.Array")!.GetMembers("Empty").OfType<IMethodSymbol>().Single();
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        var firstCall = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.ValueText == "First").ExpressionBody!.Expression;

        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "BoxOpen")));
        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "BoxClosed")));
        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "Metadata")));
        Assert.IsFalse(witness.BoxesTypeParameter(metadataMethod));
        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "ForwardExternal")));
        Assert.IsNull(witness.GetForwardingCaller((IInvocationOperation)model.GetOperation(firstCall)!));
    }

    [TestMethod]
    public void BoxingWitness_DoesNotTreatLocalFunctionsAsModuleHelpers()
    {
        var compilation = Compile("""
            public static class Fixture
            {
                private static object Box<T>(T value) => value;

                private static object Outer<T>(T value)
                {
                    object Local() => Box(value);
                    return new object();
                }
            }
            """);
        var witness = new GenericRuntimeWitness(compilation, compilation.GetTypeByMetadataName("Fixture")!);
        var tree = compilation.SyntaxTrees.Single();
        var model = compilation.GetSemanticModel(tree);
        var local = tree.GetRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>().Single();
        var operation = (IInvocationOperation)model.GetOperation(local.ExpressionBody!.Expression)!;

        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "Outer")));
        Assert.IsTrue(witness.BoxesTypeParameter(operation.TargetMethod));
        Assert.IsNull(witness.GetForwardingCaller(operation));
    }

    [TestMethod]
    public void BoxingWitness_TracksLocalBindingsAcrossNestedBlocksAndNonLocalWrites()
    {
        var compilation = Compile("""
            using System;
            public static class Fixture
            {
                private static Func<object> Stored { get; set; }

                public static Func<object> Nested<T>(T value)
                {
                    Func<object> result = () => value;
                    result = () => new object();
                    { return result; }
                }

                public static Func<object> Writes<T>(T value, Func<object>[] targets)
                {
                    Func<object> result = () => new object();
                    if (targets.Length > 0)
                        result = () => value;
                    targets[0] = () => new object();
                    Stored = () => new object();
                    return result;
                }

                public static Func<object> WritesOnly<T>(T value, Func<object>[] targets)
                {
                    Func<object> result = () => new object();
                    targets[0] = () => value;
                    Stored = () => value;
                    return result;
                }

                public static Func<object> Joined<T>(T value, bool condition)
                {
                    Func<object> result;
                    if (condition) result = () => value;
                    else result = () => new object();
                    int first = 1, second = 2;
                    return result;
                }

                public static Func<object> UnrelatedInitializer<T>(T value)
                {
                    Func<object> result = () => value;
                    int ignored = Environment.TickCount;
                    return result;
                }

                public static Func<object> RefAlias<T>(T value)
                {
                    Func<object> result = () => value;
                    ref Func<object> alias = ref result;
                    alias = ref result;
                    ref Func<object> secondAlias = ref result;
                    return result;
                }

                public static Func<object> Uninitialized<T>(T value)
                {
                    Func<object> result;
                    if (true) result = () => value;
                    return result;
                }

                public static Func<object> NestedConditionalReturn<T>(T value, bool condition)
                {
                    Func<object> result = () => value;
                    if (condition)
                    {
                        return result;
                    }
                    return () => new object();
                }

                public static Func<object> UnrelatedDeclaration<T>(T value)
                {
                    Func<object> result = () => value;
                    int unused;
                    return result;
                }

                public static Func<object> DiscardedDeclarationAtJoin<T>(T value, bool condition)
                {
                    Func<object> result = NewObject;
                    Func<object> unused;
                    if (condition)
                        unused = () => value;
                    return result;
                }

                private static object NewObject() => new object();
            }
            """);
        var witness = new GenericRuntimeWitness(compilation, compilation.GetTypeByMetadataName("Fixture")!);

        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "Nested")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "Writes")));
        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "WritesOnly")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "Joined")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "UnrelatedInitializer")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "RefAlias")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "Uninitialized")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "NestedConditionalReturn")));
        Assert.IsTrue(witness.BoxesTypeParameter(Method(compilation, "UnrelatedDeclaration")));
        Assert.IsFalse(witness.BoxesTypeParameter(Method(compilation, "DiscardedDeclarationAtJoin")));
    }

    private static IMethodSymbol Method(CSharpCompilation compilation, string name)
        => compilation.GetTypeByMetadataName("Fixture")!.GetMembers(name).OfType<IMethodSymbol>().Single();

    private static CSharpCompilation Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("GenericWitnessContracts", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(diagnostic => diagnostic.ToString())));
        return compilation;
    }
}
