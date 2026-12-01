using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Jazor.Compiler;
using Jazor.ComplierTest;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public void StandaloneWalker_RejectsConstrainedAdditionWithoutModuleWitnesses()
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using System.Numerics;
            public static class Fixture
            {
                public static T Add<T>(T left, T right)
                    where T : IAdditionOperators<T, T, T> => left + right;
            }
            """, TestMetadataReferences.PreviewParseOptions, path: "standalone-witness.cs");
        var compilation = CSharpCompilation.Create("StandaloneWitness", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray());
        var expression = tree.GetRoot().DescendantNodes().OfType<BinaryExpressionSyntax>().Single();
        var operation = compilation.GetSemanticModel(tree).GetOperation(expression)!;

        var error = Assert.ThrowsExactly<OperationTransformationException>(
            () => new SemanticWalker(true).Visit(operation, new SenseArgument()));

        Assert.AreEqual(OperationKind.BinaryOperator, error.Kind);
        Assert.Contains("requires a concrete generic runtime implementation", error.Message);
        Assert.AreSame(tree, error.SourceLocation.SourceTree);
        Assert.AreEqual(expression.Span, error.SourceLocation.SourceSpan);
    }

    [TestMethod]
    [DataRow("++value", OperationKind.Increment)]
    [DataRow("value += delta", OperationKind.CompoundAssignment)]
    public async Task ConstrainedMutation_IdentifiesTheAuthoredOperator(string expression, OperationKind kind)
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile($$"""
            using System.Numerics;
            public static class M
            {
                public static T Run<T>(T value, T delta)
                    where T : IIncrementOperators<T>, IAdditionOperators<T, T, T>
                    => {{expression}};
            }
            """));

        Assert.AreEqual(kind, error.Kind);
        Assert.Contains("requires a concrete generic runtime implementation", error.Message);
        Assert.AreEqual(expression, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConditionalRefValueRead_IdentifiesTheStorageSelection()
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile("""
            public static class M
            {
                public static int Run(bool selectLeft, ref int left, ref int right)
                    => 1 + (selectLeft ? ref left : ref right);
            }
            """));

        Assert.AreEqual(OperationKind.Conditional, error.Kind);
        Assert.Contains("Reference aliases", error.Message);
        Assert.AreEqual("selectLeft ? ref left : ref right",
            error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }
}
