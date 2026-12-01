using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task SourceInterfacePattern_UsesNarrowedInputAfterNominalCheck()
    {
        await AssertJavaScriptAsync("""
            public interface IMarker { }
            public sealed class Marked : IMarker { }
            public sealed class Other { }

            public static bool Run(int kind)
            {
                object value = kind == 0 ? (object)new Marked() : kind == 1 ? new Other() : null;
                return value is Marked and IMarker;
            }
            """, """
            assert.equal(Run(0), true);
            assert.equal(Run(1), false);
            assert.equal(Run(2), false);
            """);
    }

    [TestMethod]
    public async Task GenericPattern_BoxedNullableOfTypeParameterMatchesOnlyWhenPresent()
    {
        await AssertJavaScriptAsync("""
            private static bool Match<T>(T? value) where T : struct
            {
                object boxed = value;
                return boxed is T;
            }
            public static bool Run(bool present) => Match<int>(present ? 0 : (int?)null);
            """, """
            assert.equal(Run(true), true);
            assert.equal(Run(false), false);
            """);
    }

    [TestMethod]
    public async Task GenericPattern_SwitchStatementPreservesConstrainedInputAndNull()
    {
        await AssertJavaScriptAsync("""
            private static int Pick<T>(T value) where T : class
            {
                object boxed = value;
                switch (boxed)
                {
                    case T captured when captured != null: return 1;
                    default: return 0;
                }
            }

            public static int Run(bool present) => Pick(present ? "value" : null);
            """, """
            assert.equal(Run(true), 1);
            assert.equal(Run(false), 0);
            """);
    }

    [TestMethod]
    public async Task RecordEquality_FloatFieldsCompareNaNAndFiniteValues()
    {
        await AssertJavaScriptAsync("""
            public sealed record Reading(float Value);

            public static bool Run(int kind)
            {
                var left = new Reading(float.NaN);
                var right = new Reading(kind == 0 ? float.NaN : 1f);
                return left.Equals(right);
            }
            """, """
            assert.equal(Run(0), true);
            assert.equal(Run(1), false);
            """);
    }

    [TestMethod]
    public async Task NumericPattern_UninitializedLocalAssignmentDoesNotReuseAnotherValue()
    {
        var converter = CreateConverter("""
            public static bool Run()
            {
                object boxed;
                boxed = 1;
                return boxed is int;
            }
            """, out var model);
        var diagnostic = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("CLR boxing identities", diagnostic.Message);
        Assert.AreEqual("boxed is int", model.SyntaxTree.GetText().ToString(diagnostic.SourceLocation.SourceSpan));
    }
}
