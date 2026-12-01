namespace Jazor.CompilerTest;

public sealed partial class OrdinaryLibraryImportTests
{
    [TestMethod]
    public void Import_ExternalBaseReportsTheRecoveredClassAndBase()
    {
        using var fixture = new Fixture("""
            namespace Ordinary;
            public sealed class Failure : System.Exception
            {
                public Failure() { }
            }
            """);

        var error = Assert.Throws<NotSupportedException>(() =>
            fixture.Plan("public static Ordinary.Failure Run() => new Ordinary.Failure();"));

        StringAssert.Contains(error.Message, "Imported class 'Ordinary.Failure' has unsupported external base 'System.Exception'");
    }
}
