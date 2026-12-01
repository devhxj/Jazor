using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task TupleDeconstruction_EvaluatesDiscardsBeforeDestinationSetters()
    {
        await AssertJavaScriptAsync("""
            private static string trace;

            public sealed class Destination
            {
                public int Value
                {
                    set { trace += "S"; }
                }
            }

            private static int Read(int slot, bool fail)
            {
                trace += slot;
                if (fail) throw new System.Exception("rhs");
                return slot;
            }

            public static string Run(bool fail)
            {
                trace = "";
                var destination = new Destination();
                try
                {
                    (destination.Value, _) = (Read(1, false), Read(2, fail));
                }
                catch (System.Exception)
                {
                    trace += "C";
                }
                return trace;
            }
            """, """
            assert.equal(Run(false), "12S");
            assert.equal(Run(true), "12C");
            """);
    }

    [TestMethod]
    public async Task ForEach_NestedCustomDeconstructionReportsUnsupportedElementConversion()
    {
        var converter = CreateConverter("""
            public sealed class Pair
            {
                public void Deconstruct(out int head, out (int, int) tail)
                {
                    head = 1;
                    tail = (2, 3);
                }
            }

            public static double Run(Pair[] pairs)
            {
                foreach ((int head, (double middle, int last)) in pairs)
                    return head + middle + last;
                return 0;
            }
            """, out var model);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("Conversion from 'int' to 'double' in foreach deconstruction is not supported", error.Message);
        Assert.Contains("middle", model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ForEach_NestedCustomDeconstructionCapturesEachIteration()
    {
        await AssertJavaScriptAsync("""
            public sealed class Pair
            {
                private readonly int value;
                public Pair(int value) { this.value = value; }
                public void Deconstruct(out int head, out (int, int) tail)
                {
                    head = value;
                    tail = (value + 1, value + 2);
                }
            }

            public static int Run()
            {
                System.Func<int> first = () => 0;
                System.Func<int> second = () => 0;
                foreach (var (head, (middle, last)) in new[] { new Pair(1), new Pair(4) })
                {
                    if (head == 1)
                        first = () => head * 100 + middle * 10 + last;
                    else
                        second = () => head * 100 + middle * 10 + last;
                }
                return first() * 1000 + second();
            }
            """, """
            assert.equal(Run(), 123456);
            """);
    }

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
