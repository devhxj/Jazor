namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_TupleReturns_UseDeclaredSlotNamesForInferredElements()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static int calls;
                private static int Next(int value) { calls++; return value; }
                private static (int, int) Unnamed(int value) => (value, Next(2));
                private static (int first, (int inner, int last) nested) Renamed(int value)
                {
                    var nested = (value, Next(4));
                    return (value, nested);
                }

                public static int Run()
                {
                    var unnamed = Unnamed(1);
                    var renamed = Renamed(3);
                    return unnamed.Item1 * 10000 + unnamed.Item2 * 1000 +
                        renamed.first * 100 + renamed.nested.inner * 10 + renamed.nested.last + calls;
                }
            }
            """, 12336);
}
