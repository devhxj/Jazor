namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task UsingCleanup_DisposesBeforeDispatchedBreakOrContinue()
    {
        await AssertJavaScriptAsync("""
            private static string trace;
            public sealed class Resource : System.IDisposable
            {
                public Resource() { trace += "A"; }
                public void Dispose() { trace += "D"; }
            }

            public static string Run(bool continueLoop)
            {
                trace = "";
                for (int index = 0; index < 2; index++)
                {
                    using (new Resource())
                    {
                        if (index == 0) goto Transfer;
                        trace += "B";
                    Transfer:
                        if (continueLoop) continue;
                        break;
                    }
                }
                return trace;
            }
            """, """
            assert.equal(Run(false), "AD");
            assert.equal(Run(true), "ADABD");
            """);
    }

    [TestMethod]
    public async Task CatchDispatch_RethrowsOriginalErrorAndRunsFinally()
    {
        await AssertJavaScriptAsync("""
            private static string trace;
            public static string Run()
            {
                trace = "";
                try
                {
                    try
                    {
                        throw new System.Exception("original");
                    }
                    catch
                    {
                        goto Rethrow;
                    Rethrow:
                        throw;
                    }
                    finally
                    {
                        trace += "F";
                    }
                }
                catch (System.Exception error)
                {
                    return trace + error.Message;
                }
            }
            """, """
            assert.equal(Run(), "Foriginal");
            """);
    }
}
