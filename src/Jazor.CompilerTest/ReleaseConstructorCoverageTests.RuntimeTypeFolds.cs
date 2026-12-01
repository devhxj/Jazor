namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public async Task Convert_SourceInterfaceVariance_UsesConstructedTypesThroughLocalUpcasts()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                public interface IProducer<out T> { }
                public interface IConsumer<in T> { }
                public sealed class Producer : IProducer<string> { }
                public sealed class Consumer : IConsumer<object> { }

                public static int Run()
                {
                    object producer = (IProducer<string>)new Producer();
                    object consumer = (IConsumer<object>)new Consumer();
                    object boxed = (long)1;
                    return (producer is IProducer<object> ? 1 : 0)
                        + (consumer is IConsumer<string> ? 2 : 0)
                        + (producer is IProducer<int> ? 4 : 0)
                        + (boxed is long ? 8 : 0)
                        + (boxed is int ? 16 : 0);
                }
            }
            """, 11);
    }

    [TestMethod]
    public async Task Convert_ErasedInterfaceThroughExplicitUpcasts_PreservesRuntimeIdentity()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                public sealed class Resource : System.IDisposable
                {
                    public void Dispose() { }
                }

                public static int Run()
                {
                    object value = (System.IDisposable)new Resource();
                    object alias = (object)value;
                    object absent = (System.IDisposable)null;
                    return (alias is System.IDisposable ? 1 : 0)
                        + (absent is System.IDisposable ? 2 : 0);
                }
            }
            """, 1);
    }
}
