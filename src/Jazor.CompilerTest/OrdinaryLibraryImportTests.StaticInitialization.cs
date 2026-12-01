namespace Jazor.CompilerTest;

public sealed partial class OrdinaryLibraryImportTests
{
    [TestMethod]
    public void Import_StaticInitializerReadsAnotherTypesProperty_IdentifiesBothTypes()
    {
        using var fixture = new Fixture("""
            namespace Ordinary;
            public static class State
            {
                public static int Value { get; } = Helper.Value;
            }

            public static class Helper
            {
                public static int Value => 42;
            }
            """);

        var error = Assert.Throws<NotSupportedException>(() => fixture.Plan(
            "public static int Run() => Ordinary.State.Value;"));

        Assert.Contains("Ordinary.State.Value", error.Message);
        Assert.Contains("Ordinary.Helper", error.Message);
        Assert.Contains("Cross-type initialization", error.Message);
    }

    [TestMethod]
    public void Import_StaticInitializerWritesAnotherTypesProperty_IdentifiesBothTypes()
    {
        using var fixture = new Fixture("""
            namespace Ordinary;
            public static class State
            {
                public static int Value { get; } = Initialize();

                private static int Initialize()
                {
                    Helper.Value = 42;
                    return 1;
                }
            }

            public static class Helper
            {
                private static int stored;
                public static int Value { set => stored = value; }
            }
            """);

        var error = Assert.Throws<NotSupportedException>(() => fixture.Plan(
            "public static int Run() => Ordinary.State.Value;"));

        Assert.Contains("Ordinary.State.Value", error.Message);
        Assert.Contains("Ordinary.Helper", error.Message);
        Assert.Contains("Cross-type initialization", error.Message);
    }

    [TestMethod]
    [DataRow("Counter += 2;")]
    [DataRow("Counter++;")]
    public void Import_StaticInitializerUpdatesSameTypesProperty_FollowsSetterBody(string update)
    {
        using var fixture = new Fixture($$"""
            namespace Ordinary;
            public static class State
            {
                private static int stored;
                private static int Counter
                {
                    get => stored;
                    set => stored = Helper.Rewrite(value);
                }

                public static int Value { get; } = Initialize();

                private static int Initialize()
                {
                    {{update}}
                    return 1;
                }
            }

            public static class Helper
            {
                public static int Rewrite(int value) => value * 2;
            }
            """);

        var error = Assert.Throws<NotSupportedException>(() => fixture.Plan(
            "public static int Run() => Ordinary.State.Value;"));

        Assert.Contains("Ordinary.State.Value", error.Message);
        Assert.Contains("Ordinary.Helper", error.Message);
        Assert.Contains("Cross-type initialization", error.Message);
    }
}
