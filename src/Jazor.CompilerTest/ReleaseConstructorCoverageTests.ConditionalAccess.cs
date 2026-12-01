namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public async Task Convert_ConditionalFieldArrayLength_SkipsIndexAndReturnsNullableResult()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                private static int reads;
                private static int GetIndex() { reads++; return 0; }
                public sealed class Box { public string[] Items = ["abc"]; }
                private static int? Read(Box? box) => box?.Items[GetIndex()].Length;
                public static int Run()
                {
                    if (Read(null) != null || reads != 0)
                        return -1;
                    return Read(new Box()) == 3 && reads == 1 ? 1 : -2;
                }
            }
            """, 1);
    }
}
