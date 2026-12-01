namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    public Task NestedDeconstruction_PreservesNamedTupleValuesAndAssignmentOrder() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private static string trace = "";

            private sealed class Pair
            {
                public void Deconstruct(out int first, out (int left, int right) rest)
                {
                    trace += "D";
                    first = 4;
                    rest = (6, 8);
                }
            }

            private static (int head, (int left, int right) tail) Read()
            {
                trace += "T";
                return (2, (3, 5));
            }

            public static string Run()
            {
                trace = "";
                (int top, (int east, int west) tail) expected = (2, (3, 5));
                var matches = expected == Read();
                int head = 0, left = 0, right = 0;
                (head, (left, right)) = new Pair();
                return $"{trace}:{matches}:{head},{left},{right}";
            }
        }
        """);
    [TestMethod]
    public Task DeconstructionAssignmentResult_PreservesDiscardAndSetterEvaluation() => AssertMatchesClrAsync("""
        public static class Subject
        {
            private static string trace = "";
            private static Destination destination = null!;

            private sealed class Destination
            {
                public int Stored { get; private set; }
                public int Value { set { trace += "W"; Stored = value; } }
            }

            private sealed class Pair
            {
                public void Deconstruct(out int first, out int second)
                {
                    trace += "D";
                    first = 6;
                    second = 8;
                }
            }

            private static Destination Select() { trace += "L"; return destination; }
            private static (int first, int second) Read() { trace += "T"; return (2, 4); }

            public static string Run()
            {
                trace = "";
                destination = new Destination();
                var tuple = ((Select().Value, _) = Read());
                var custom = ((Select().Value, _) = new Pair());
                return $"{trace}:{tuple.Item1},{tuple.Item2}:{custom.Item1},{custom.Item2}:{destination.Stored}";
            }
        }
        """);

}
