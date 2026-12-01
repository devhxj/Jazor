namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public Task NestedInitializer_UsesTheSelectedHiddenField() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private sealed class Leaf { public int Value; }

            private class Base { public Leaf Item = new() { Value = 1 }; }
            private sealed class Derived : Base
            {
                public new Leaf Item = new() { Value = 2 };
            }

            public static string Run()
            {
                var value = new Derived { Item = { Value = 9 } };
                return $"{((Base)value).Item.Value}:{value.Item.Value}";
            }
        }
        """);

    [TestMethod]
    public Task IndexedInitializer_CallsBoundSetterAfterEvaluatingIndices() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private static string trace = "";
            private static int Mark(int value) { trace += value; return value; }

            private sealed class Grid
            {
                public int this[int row, int column]
                {
                    set { trace += $"{row}{column}{value}"; }
                }
            }

            public static string Run()
            {
                _ = new Grid { [Mark(1), Mark(2)] = Mark(3) };
                return trace;
            }
        }
        """);

    [TestMethod]
    public Task NestedIndexedAssignments_UseArrayAndImplicitIndexerStorage() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private static string trace = "";
            private static int Mark(int value) { trace += value; return value; }

            private sealed class Cursor
            {
                public int Length { get { trace += "L"; return 2; } }
                public int this[int index] { set => trace += $"{index}{value}"; }
            }

            private sealed class Holder
            {
                private int[] items = [0, 0];
                public int[] Items { get { trace += "A"; return items; } }
                public Cursor Cursor { get { trace += "C"; return new Cursor(); } }
            }

            public static string Run()
            {
                var holder = new Holder { Items = { [^Mark(1)] = Mark(2) }, Cursor = { [^Mark(1)] = Mark(3) } };
                return $"{trace}:{holder.Items[1]}";
            }
        }
        """);

    [TestMethod]
    public Task NestedIndexedAssignments_FromStartSkipTheLengthGetter() => AssertMatchesClrAsync("""
        using System;

        public static class Subject
        {
            private static string trace = "";
            private static int Mark(int value) { trace += value; return value; }

            private sealed class Leaf
            {
                public int Value { set => trace += value; }
            }

            private sealed class Cursor
            {
                public int Length { get { trace += "L"; return 2; } }
                public Leaf this[int index]
                {
                    get { trace += index; return new Leaf(); }
                    set => trace += index;
                }
            }

            private sealed class OuterCursor
            {
                public int Length { get { trace += "O"; return 2; } }
                public Cursor this[int index] { get { trace += index; return new Cursor(); } }
            }

            private sealed class Holder
            {
                public int[] Items { get; } = [0, 0];
                public OuterCursor Cursor { get; } = new();
            }

            public static string Run()
            {
                var holder = new Holder
                {
                    Items = { [Mark(1)] = Mark(2) },
                    Cursor =
                    {
                        [(Index)Mark(0)] = { [(Index)Mark(1)] = { Value = Mark(3) } },
                        [(Index)Mark(0)] = { [(Index)Mark(1)] = new Leaf() }
                    }
                };
                return $"{trace}:{holder.Items[1]}";
            }
        }
        """);

    [TestMethod]
    public Task NestedDictionaryInitializer_ReadsTheMappedIndexer() => AssertMatchesClrAsync("""
        using System.Collections.Generic;

        public static class Subject
        {
            private sealed class Leaf { public int Value; }

            private sealed class Holder
            {
                public Dictionary<string, Leaf> Values { get; } = new() { ["key"] = new Leaf() };
            }

            public static string Run()
            {
                var holder = new Holder { Values = { ["key"] = { Value = 42 } } };
                return holder.Values["key"].Value.ToString();
            }
        }
        """);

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
    public Task EmptyNestedInitializer_SkipsTheMappedGetterOnANullReceiver() => AssertMatchesClrAsync("""
        using System;

        public static class Subject
        {
            private sealed class Holder
            {
                public Uri Address { get; } = null!;
            }

            public static string Run()
            {
                _ = new Holder { Address = { AbsolutePath = { } } };
                return "ok";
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
