using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task GenericPattern_SwitchArmsRetainDiscriminantThroughImmutableAlias()
    {
        await AssertJavaScriptAsync("""
            private static T Select<T>(T value, T fallback) where T : class
            {
                object original = value;
                object alias = original;
                return alias switch { T capture => capture, _ => fallback };
            }

            public static string Run(bool exists) => Select(exists ? "match" : null, "fallback");
            """, """
            assert.equal(Run(true), "match");
            assert.equal(Run(false), "fallback");
            """);
    }

    [TestMethod]
    public async Task SharedAliasPattern_DoesNotFoldInitializerAcrossLoopIterations()
    {
        var converter = CreateConverter("""
            public static bool Run()
            {
                object current = System.Threading.Tasks.Task.FromResult(1);
                for (int iteration = 0; iteration < 2; iteration++)
                {
                    if (iteration == 1)
                        return current is System.Threading.Tasks.Task<int>;
                    current = new object();
                }
                return true;
            }
            """, out var model);

        var diagnostic = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("Promise", diagnostic.Message);
        Assert.AreEqual("current is System.Threading.Tasks.Task<int>",
            model.SyntaxTree.GetText().ToString(diagnostic.SourceLocation.SourceSpan));
    }
}
