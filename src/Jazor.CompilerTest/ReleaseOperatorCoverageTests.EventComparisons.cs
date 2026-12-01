namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_EventAndDelegateComparisons_PreserveReferenceAndNullSemantics()
        => AssertRuntimeResult("""
            using System;

            public static class TestModule
            {
                public sealed class Owner
                {
                    public event Action Changed;
                    public bool Empty() => null == Changed;
                    public bool Same(Action handler) => handler == Changed;
                }

                private static void Handler() { }

                public static int Run()
                {
                    var owner = new Owner();
                    int result = owner.Empty() ? 1 : 0;
                    Action handler = Handler;
                    owner.Changed += handler;
                    if (!owner.Empty() && owner.Same(handler)) result += 2;
                    owner.Changed -= handler;
                    if (owner.Empty() && !owner.Same(handler)) result += 4;
                    return result;
                }
            }
            """, 7);
}
