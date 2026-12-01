using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class OrdinaryLibraryImportTests
{
    [TestMethod]
    public async Task Import_ResolvesAnOverloadThroughTheReferencedImplementationAssembly()
    {
        using var dependency = new Fixture("""
            namespace Dependency;
            public sealed class Value(int number)
            {
                public int Number => number;
            }
            public static class Reader
            {
                public static int Read(Value value) => value.Number;
                public static int Read(object value) => -1;
            }
            """, assemblyName: "Dependency");
        using var fixture = new Fixture("""
            namespace Ordinary;
            public static class Entry
            {
                public static int Read() => Dependency.Reader.Read(new Dependency.Value(42));
            }
            """, useReferenceAssembly: true, dependencies: [new FileInfo(dependency.LibraryPath)]);

        await fixture.Compile("""
            public static int Run()
            {
                int[] numbers = [Ordinary.Entry.Read()];
                return numbers is [var first] ? first : 0;
            }
            """);
        await fixture.AssertRun(42);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Import_ForeachOverRecoveredCursor_RejectsMissingCursorProtocol(bool useReferenceAssembly)
    {
        using var fixture = new Fixture("""
            namespace Ordinary;
            public sealed class Cursor
            {
                public Cursor GetEnumerator() => this;
                public int Current => 1;
                public bool MoveNext() => false;
            }
            """, useReferenceAssembly);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => fixture.Compile("""
            public static int Run()
            {
                int sum = 0;
                foreach (var value in new Ordinary.Cursor()) sum += value;
                return sum;
            }
            """));

        Assert.Contains("require parameterless instance members on emitted classes", error.Message);
        Assert.StartsWith("foreach (var value in new Ordinary.Cursor())",
            error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Import_PropertyPatternOnRecoveredField_UsesTheBoundFieldStorage()
    {
        using var fixture = new Fixture("""
            namespace Ordinary;

            public class Base
            {
                public int Value = 4;
            }

            public sealed class Derived : Base
            {
                public new int Value = 2;
            }
            """, useReferenceAssembly: true);

        await fixture.Compile("""
            public static int Run()
            {
                var item = new Ordinary.Derived();
                if (item is { Value: var derived } && (Ordinary.Base)item is { Value: var inherited })
                    return inherited * 10 + derived;
                return 0;
            }
            """);

        await fixture.AssertRun(42);
    }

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
