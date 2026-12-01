using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task SourceForEach_InheritedPatternMembers_UseBoundCursorMembers()
    {
        await AssertJavaScriptAsync("""
            public class CursorBase
            {
                private int index;
                public int Current => index * 10;
                public bool MoveNext() => ++index <= 2;
            }

            public sealed class Cursor : CursorBase { }

            public class CollectionBase
            {
                public Cursor GetEnumerator() => new Cursor();
            }

            public sealed class Collection : CollectionBase { }

            public static int Run()
            {
                int total = 0;
                foreach (var item in new Collection())
                    total += item;
                return total;
            }
            """, """
            assert.equal(Run(), 30);
            """);
    }

    [TestMethod]
    [DataRow("sealed class", "public extern int Current { get; }", "public bool MoveNext() => false;",
        DisplayName = "Extern Current getter")]
    [DataRow("sealed class", "public int Current => 1;", "public extern bool MoveNext();",
        DisplayName = "Extern MoveNext")]
    [DataRow("sealed record", "public int Current => 1;", "public bool MoveNext() => false;",
        DisplayName = "Record cursor")]
    public async Task SourceForEach_CursorWithoutEmittedProtocol_ReportsAuthoredLoop(
        string cursorKind, string current, string advance)
    {
        var converter = CreateConverter($$"""
            public static void Run()
            {
                foreach (var item in new Collection()) { }
            }

            public sealed class Collection
            {
                public Cursor GetEnumerator() => new Cursor();
            }

            public {{cursorKind}} Cursor
            {
                {{current}}
                {{advance}}
            }
            """, out var model);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("parameterless instance members on emitted classes", error.Message);
        Assert.StartsWith("foreach (var item in new Collection())",
            model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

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
