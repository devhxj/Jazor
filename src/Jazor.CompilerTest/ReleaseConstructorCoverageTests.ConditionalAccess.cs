namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public async Task Convert_ConditionalSourceMembers_ReturnNullToNullableConsumers()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                public sealed class Box
                {
                    public bool Flag;
                    public bool Active => Flag;
                    public int Count() => 3;
                }
                private static int reads;
                private static Box? Read(Box? box) { reads++; return box; }
                private static int Probe(Box? box)
                {
                    bool? field = Read(box)?.Flag;
                    bool? property = Read(box)?.Active;
                    int? count = Read(box)?.Count() + 1;
                    return (field == null ? 1 : 0) + (property == null ? 2 : 0)
                        + (count == null ? 4 : count.Value);
                }
                public static int Run() => Probe(null) * 100 + Probe(new Box()) * 10 + reads;
            }
            """, 746);
    }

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
