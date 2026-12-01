using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public void FunctionTraversal_VisitsSwitchChildrenOnceAndKeepsLocalFunctionBoundaries()
    {
        var compilation = Compile("""
            public static class Subject
            {
                public static int Run(int input)
                {
                    static int Local(int value) => value + 5;
                    switch (input)
                    {
                        case > 0 when input < 10:
                            return input switch { 1 => Local(input), _ => 2 };
                        default:
                            return 3;
                    }
                }
            }
            """);
        var tree = compilation.SyntaxTrees.Single();
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var body = (IBlockOperation)compilation.GetSemanticModel(tree).GetOperation(declaration.Body!)!;
        var operations = OperationTree.EnumerateInFunction(body).ToArray();

        CollectionAssert.AreEqual(new object[] { 0, 10, 1, 2, 3 }, Literals(operations));
        Assert.HasCount(operations.Length, operations.Distinct().ToList());
        Assert.IsFalse(OperationTree.ContainsOperation(body, op => op is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add }));
        CollectionAssert.AreEqual(new object[] { 5, 0, 10, 1, 2, 3 },
            Literals(OperationTree.EnumerateInFunction(body, nested => nested is ILocalFunctionOperation)));

        static object[] Literals(IEnumerable<IOperation> operations) =>
            operations.OfType<ILiteralOperation>().Select(op => op.ConstantValue.Value!).ToArray();
    }
}
