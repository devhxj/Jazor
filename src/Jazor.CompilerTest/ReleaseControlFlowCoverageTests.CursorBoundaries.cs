using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task SourceForEach_RefIterationReportsTheAuthoredLoop()
    {
        var converter = CreateConverter("""
            public static void Run()
            {
                foreach (ref int item in new Cursor()) item++;
            }

            public sealed class Cursor
            {
                private int item;
                public Cursor GetEnumerator() => this;
                public ref int Current => ref item;
                public bool MoveNext() => true;
            }
            """, out var model);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("by-value Current and iteration variables", error.Message);
        Assert.Contains("foreach (ref int item", model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task AsyncForEach_NonGenericAwaitableAdvanceReportsTheAuthoredLoop()
    {
        var converter = CreateConverter("""

            public sealed class Cursor
            {
                public Cursor GetAsyncEnumerator() => this;
                public int Current => 1;
                public Advance MoveNextAsync() => new Advance();
            }

            public sealed class Advance
            {
                public System.Runtime.CompilerServices.TaskAwaiter<bool> GetAwaiter() => throw new System.Exception();
            }

            public static async System.Threading.Tasks.Task Run()
            {
                await foreach (var item in new Cursor()) { }
            }
            """, out var model);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("Task<bool> or ValueTask<bool> for MoveNextAsync", error.Message);
        Assert.Contains("await foreach", model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task AsyncForEach_ExplicitInterfaceDisposalRunsAfterBreakAndExhaustion()
    {
        await AssertJavaScriptAsync("""
            private static string trace;
            public sealed class Cursor : System.IAsyncDisposable
            {
                private bool started;
                public Cursor GetAsyncEnumerator() { trace += "G"; return this; }
                public int Current { get { trace += "C"; return 9; } }
                public async System.Threading.Tasks.ValueTask<bool> MoveNextAsync()
                {
                    await System.Threading.Tasks.Task.CompletedTask;
                    trace += "M";
                    var next = !started;
                    started = true;
                    return next;
                }
                async System.Threading.Tasks.ValueTask System.IAsyncDisposable.DisposeAsync()
                {
                    await System.Threading.Tasks.Task.CompletedTask;
                    trace += "D";
                }
            }

            public static async System.Threading.Tasks.Task<string> Run(bool stop)
            {
                trace = "";
                await foreach (var value in new Cursor())
                {
                    trace += value;
                    if (stop) break;
                }
                return trace;
            }
            """, """
            assert.equal(await Run(true), "GMC9D");
            assert.equal(await Run(false), "GMC9MD");
            """);
    }
}
