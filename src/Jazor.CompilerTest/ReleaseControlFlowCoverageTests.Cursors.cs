using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    [DataRow("public sealed record Cursor { public int Current => 1; public bool MoveNext() => false; }")]
    [DataRow("public interface Cursor { int Current { get; } bool MoveNext(); }")]
    public async Task SourceForEach_CursorWithoutAnEmittedClassReportsAuthoredLoop(string cursor)
    {
        var converter = CreateConverter($$"""
            {{cursor}}
            public sealed class Source
            {
                public Cursor GetEnumerator() => null;
            }

            public static void Run()
            {
                foreach (var value in new Source()) { }
            }
            """, out var model);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("parameterless instance members on emitted classes", error.Message);
        Assert.Contains("foreach (var value in new Source())",
            model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task SourceForEach_ReferenceElementConversionReadsCurrentOnceBeforeBody()
    {
        await AssertJavaScriptAsync("""
            private static string trace;
            public class Item { public int Value => 7; }
            public sealed class Derived : Item { }
            public sealed class Cursor
            {
                private int count;
                public Cursor GetEnumerator() { trace += "G"; return this; }
                public bool MoveNext() { trace += "M"; return ++count == 1; }
                public Derived Current { get { trace += "C"; return new Derived(); } }
            }

            public static string Run()
            {
                trace = "";
                foreach (Item item in new Cursor()) trace += item.Value;
                return trace;
            }
            """, """
            assert.equal(Run(), "GMC7M");
            """);
    }
}
