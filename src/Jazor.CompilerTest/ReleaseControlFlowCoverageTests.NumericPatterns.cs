namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task NumericPattern_BoxedNullableMatchesOnlyUnderlyingClrTypeAndPreservesRead()
    {
        await AssertJavaScriptAsync("""
            private static int reads;

            private static int? Read(bool hasValue)
            {
                reads++;
                return hasValue ? 7 : (int?)null;
            }

            public static int Run(bool hasValue)
            {
                reads = 0;
                object value = Read(hasValue);
                return (value is int number ? number * 10 : 0) + (value is double ? 100 : 0) + reads;
            }
            """, """
            assert.equal(Run(true), 71);
            assert.equal(Run(false), 1);
            """);
    }
}
