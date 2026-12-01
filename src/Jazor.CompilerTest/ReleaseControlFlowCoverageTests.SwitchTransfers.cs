namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task SwitchGoto_NestedAndLocalFunctionTransfersUseTheirBoundLabels()
    {
        await AssertJavaScriptAsync("""
            public static string Run(int input)
            {
                string trace = "";
                switch (input)
                {
                    case 0:
                        trace += "O";
                        switch (input)
                        {
                            case 0: trace += "I"; goto default;
                            case 1: trace += "J"; break;
                            default: trace += "D"; goto case 1;
                        }

                        RunLocal();
                        goto case 1;
                    case 1: return trace + "X";
                    default: goto case 0;
                }

                void RunLocal()
                {
                    switch (input)
                    {
                        case 0: trace += "L"; goto default;
                        case 1: trace += "M"; break;
                        default: trace += "N"; goto case 1;
                    }
                }
            }
            """, """
            assert.equal(Run(0), "OIDJLNMX");
            assert.equal(Run(1), "X");
            assert.equal(Run(9), "ODJNMX");
            """);
    }
}
