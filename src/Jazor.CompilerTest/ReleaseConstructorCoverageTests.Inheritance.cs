using Acornima;
using Jazor.Compiler;

namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public async Task Convert_InheritedDisposeSlot_DispatchesToOverride()
    {
        const string source = """
            public static class TestModule
            {
                private static int result;
                public static int Run()
                {
                    new Derived().Dispose();
                    return result;
                }
                public abstract class Base : System.IDisposable
                {
                    public abstract void Dispose();
                }
                public sealed class Derived : Base
                {
                    public override void Dispose() { result = 19; }
                }
            }
            """;
        await AssertRuntimeResult(source, 19);

        var module = await CreateConverter(source, out _).Convert();
        Assert.IsNotNull(module);
        Assert.Contains("$jazor$Dispose()", module.ToKnRECMAScript());
    }

    [TestMethod]
    public async Task Convert_ImplicitDerivedConstructor_InitializesStaticFieldsBeforeInstanceFields()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                private static int order;
                private static int Mark(int digit) => order = order * 10 + digit;
                public static int Run()
                {
                    var value = new Derived();
                    return order * 100 + value.Snapshot;
                }
                public class Base { public Base() { Mark(3); } }
                public sealed class Derived : Base
                {
                    static Derived() { Mark(1); }
                    public int Snapshot { get; } = Mark(2);
                }
            }
            """, 12312);
    }

    [TestMethod]
    public async Task Convert_ImplicitHostBaseWithOptionalInParameter_ReportsAuthoredBaseType()
    {
        var converter = CreateConverter("""
            using ECMAScript;
            [ECMAScript]
            public class HostBase { public HostBase(in int value = 3) { } }

            public static class TestModule
            {
                public interface IMarker { }

                public sealed partial class Derived : IMarker { }
                public sealed partial class Derived : HostBase { }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);
        Assert.Contains("direct super() arguments", failure.Message);
        Assert.AreEqual("HostBase", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }
    [TestMethod]
    public async Task Convert_PartialDerivedClass_UsesBoundBaseOverloadAlongsideInterface()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                public interface IMarker { }

                public class Base
                {
                    protected readonly int Marker;
                    public Base(int value) => Marker = value;
                    public Base(string value) => Marker = value.Length + 10;
                }

                public sealed partial class Derived : IMarker
                {
                    public int Read() => Marker;
                }

                public sealed partial class Derived : Base
                {
                    public Derived(int value) : base(value) { }
                    public Derived(string value) : base(value) { }
                }

                public static int Run() => new Derived(4).Read() * 100 + new Derived("abc").Read();
            }
            """, 413);
    }
    [TestMethod]
    public async Task Convert_HostBaseWithSameArityOverloads_RejectsOnlyTheBoundImportedConstructor()
    {
        var converter = CreateConverter("""
            using ECMAScript;

            [ECMAScript]
            public class HostBase
            {
                public HostBase(int value) { }

                [ECMAScript("constructor-factory")]
                public HostBase(string value) { }
            }

            public static class TestModule
            {
                public sealed class Direct : HostBase
                {
                    public Direct() : base(1) { }
                }

                public sealed class Imported : HostBase
                {
                    public Imported() : base("value") { }
                }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);
        Assert.Contains("direct super() arguments", failure.Message);
        Assert.AreEqual(": base(\"value\")", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }
    [TestMethod]
    public Task Convert_PartialDerivedFields_PreserveCompilationTreeOrderBeforeBase()
        => AssertRuntimeResult("""
            public static partial class TestModule
            {
                private static int trace;
                private static int Mark(int digit) => trace = trace * 10 + digit;
                public class Base { protected Base() => Mark(3); }

                public sealed partial class Derived : Base
                {
                    public int First = Mark(1);
                }

                public static int Run() => new Derived().First * 1000 + trace;
            }
            """, 1123, """
            public static partial class TestModule
            {
                public sealed partial class Derived
                {
                    public int Second { get; } = Mark(2);
                }
            }
            """);
}
