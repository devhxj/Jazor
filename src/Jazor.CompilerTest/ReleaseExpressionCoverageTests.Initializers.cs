namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public Task NestedListInitializer_UsesMappedAddOnTheOriginalList() => AssertMatchesClrAsync("""
        using System.Collections.Generic;

        public static class Subject
        {
            private sealed class Collection
            {
                public List<int> Values { get; } = new() { 4 };
            }

            public static string Run()
            {
                var collection = new Collection { Values = { 7, 9 } };
                return $"{collection.Values.Count}:{collection.Values[0]},{collection.Values[1]},{collection.Values[2]}";
            }
        }
        """);
    [TestMethod]
    public Task NestedInitializer_CapturesIndicesAndReadsMembersForEachAssignment() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private static string _trace = "";

            private static int Mark(string value)
            {
                _trace += value;
                return 1;
            }

            private sealed class Leaf
            {
                public int A { set => Mark("A"); }
                public int B { set => Mark("B"); }
            }

            private sealed class Branch
            {
                public int Length { get { Mark("length"); return 2; } }

                public Leaf[] Items { get { Mark("array"); return [new Leaf()]; } }

                public Leaf this[int index]
                {
                    get { Mark("branch"); return new Leaf(); }
                }
            }

            private sealed class Root
            {
                public Branch this[int index]
                {
                    get { Mark("root"); return new Branch(); }
                }
            }

            public static string Run()
            {
                _trace = "";
                _ = new Root { [Mark("outer")] = { [Mark("inner")] = { A = Mark("rhsA"), B = Mark("rhsB") } } };
                _ = new Root { [Mark("emptyOuter")] = { [Mark("emptyInner")] = { } } };
                _ = new Root { [Mark("outer")] = { [^Mark("fromEnd")] = { A = 3, B = 4 } } };
                _ = new Root { [Mark("outer")] = { [^Mark("emptyFromEnd")] = { } } };
                _ = new Root { [Mark("outer")] = { Items = { [^Mark("arrayFromEnd")] = { A = 5, B = 6 } } } };
                _ = new Root { [Mark("outer")] = { Items = { [^Mark("emptyArrayFromEnd")] = { } } } };
                return _trace;
            }
        }
        """);
}
