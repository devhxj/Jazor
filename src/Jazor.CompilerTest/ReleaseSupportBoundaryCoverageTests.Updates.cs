using Microsoft.CodeAnalysis;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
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
