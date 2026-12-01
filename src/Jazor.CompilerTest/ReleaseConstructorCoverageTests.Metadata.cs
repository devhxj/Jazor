namespace Jazor.CompilerTest;

public sealed partial class OrdinaryLibraryImportTests
{
    [TestMethod]
    public async Task Import_ReferenceAssemblyBaseConstructors_PreserveNamedEvaluationAndEmptyParams()
    {
        using var fixture = new Fixture("""
            namespace Ordinary;
            public class Overloaded
            {
                public int Value { get; }
                protected Overloaded(int first, int second, int third = 7)
                    => Value = first * 100 + second * 10 + third;
                protected Overloaded(string text) => Value = text.Length;
            }
            public class Variadic
            {
                public int Value { get; }
                protected Variadic(int first = 8, params int[] rest)
                    => Value = first * 10 + rest.Length;
            }
            public sealed class Named : Overloaded
            {
                public static int Order { get; private set; }
                private static int Step(int digit)
                {
                    Order = Order * 10 + digit;
                    return digit;
                }

                public Named() : base(second: Step(1), first: Step(2)) { }
            }
            public sealed class Empty : Variadic { }
            """, useReferenceAssembly: true);
        await fixture.Compile("""
            public static int Run()
            {
                var named = new Ordinary.Named();
                var empty = new Ordinary.Empty();
                return Ordinary.Named.Order * 100000 + named.Value * 100 + empty.Value;
            }
            """);
        await fixture.AssertRun(1221780);
    }

    [TestMethod]
    public async Task Import_ReferenceAssemblyNamedConstructor_PreservesOverloadAndInitializerEvaluation()
    {
        using var fixture = new Fixture("""
            namespace Ordinary;
            public sealed class Entry
            {
                public int Value { get; }
                public int NestedValue { get; set; }

                public Entry(string prefix, int first = 4, int second = 6)
                    => Value = prefix.Length * 100 + first * 10 + second;

                public Entry(int prefix, int first = 4, int second = 6)
                    => Value = prefix * 100 + first * 10 + second;
            }
            """, useReferenceAssembly: true);
        const string consumer = """
            public static int Run()
            {
                int order = 0;
                int Step(int digit)
                {
                    order = order * 10 + digit;
                    return digit;
                }

                var entry = new Ordinary.Entry(second: Step(2), prefix: "abc")
                {
                    NestedValue = new Ordinary.Entry(prefix: Step(3), first: Step(5)).Value
                };
                return order * 1000000 + entry.Value * 1000 + entry.NestedValue;
            }
            """;

        var output = await fixture.Compile(consumer);
        await fixture.AssertRun(235342356);
        Assert.AreEqual(output, await fixture.Compile(consumer));
    }
}
