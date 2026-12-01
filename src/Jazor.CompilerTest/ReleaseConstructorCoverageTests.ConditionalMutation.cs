namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_DelegateCompoundMutation_PreservesAccessorAndInvocationOrder()
        => AssertRuntimeResult("""
            using System;

            public static class TestModule
            {
                private static int trace;
                public sealed class Box
                {
                    private Action value = First;
                    public Action this[int index]
                    {
                        get { trace = trace * 10 + 1; return value; }
                        set { trace = trace * 10 + 3; this.value = value; }
                    }
                    public int Length => 1;
                }

                private static void First() => trace = trace * 10 + 4;
                private static void Second() => trace = trace * 10 + 5;
                private static Action Read() { trace = trace * 10 + 2; return Second; }
                public static int Run()
                {
                    var box = new Box();
                    var first = box[0] += Read();
                    first();
                    if (trace != 12345) return -1;
                    trace = 0;
                    var second = box[^1] -= Read();
                    second();
                    if (trace != 1234) return -2;
                    trace = 0;
                    Action[] items = [First];
                    var third = items[0] += Read();
                    third();
                    return trace;
                }
            }
            """, 245);

    [TestMethod]
    public Task Convert_ConditionalIndexerAndChainedCalls_SkipArgumentsOnNullReceiver()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static int trace;
                public sealed class Box
                {
                    public Box Inner => this;
                    public int Length => 1;
                    public int this[int index] { get { trace = trace * 10 + 2; return 7; } }
                    public int Read(int value) { trace = trace * 10 + 3; return value; }
                    public void Write(int value) { trace = trace * 10 + 4; }
                }

                private static int Next() { trace = trace * 10 + 1; return 1; }
                private static int? AtEnd(Box? box) => box?[^Next()];
                private static int? Chained(Box? box) => box?.Inner.Read(Next());
                private static void Write(Box? box) => box?.Write(Next());
                public static int Run()
                {
                    Write(null);
                    if (AtEnd(null) is not null || Chained(null) is not null || trace != 0) return -1;
                    var box = new Box();
                    if (AtEnd(box) != 7 || Chained(box) != 1) return -2;
                    Write(box);
                    return trace;
                }
            }
            """, 121314);
}
