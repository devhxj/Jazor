using Jazor.Compiler;

namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_ConstructorArrayReferences_CaptureLocationBeforeLaterArguments()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static int[] items;
                private static int index;

                private static int Change()
                {
                    items = [40, 50];
                    return index;
                }

                public static int Run()
                {
                    int[] original = [1, 2];
                    items = original;
                    index = 0;
                    var result = new Probe(ref items[index++], in items[0], Change());
                    return original[0] * 100 + result.Value * 10 + items[0];
                }

                public sealed class Probe
                {
                    public int Value;
                    public Probe() { }
                    public Probe(ref int destination, in int alias, int count)
                    {
                        destination = 7;
                        Value = alias + count;
                    }
                }
            }
            """, 820);

    [TestMethod]
    public Task Convert_OverloadedInConstructor_UsesLiveStaticStorageAndConvertedValue()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static int field;
                private static short narrow;
                private const int Constant = 7;

                public static int Run()
                {
                    field = 2;
                    narrow = 3;
                    var result = new Probe(ref field, (field), narrow, Constant);
                    return result.Value;
                }

                public sealed class Probe
                {
                    public int Value;
                    public Probe() { }
                    public Probe(ref int write, in int live, in int converted, in int constant)
                    {
                        write = 9;
                        narrow = 8;
                        Value = live * 100 + converted * 10 + constant;
                    }
                }
            }
            """, 937);

    [TestMethod]
    public Task Convert_OverloadedInConstructor_IdentityCastAndConstLocalUseTemporaryStorage()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                public static int Run()
                {
                    int source = 3;
                    const int constant = 4;
                    var result = new Probe(ref source, (int)source, constant);
                    return result.Value * 10 + source;
                }

                public sealed class Probe
                {
                    public int Value;
                    public Probe() { }
                    public Probe(ref int writer, in int snapshot, in int constant)
                    {
                        writer = 9;
                        Value = snapshot * 10 + constant;
                    }
                }
            }
            """, 349);

    [TestMethod]
    public Task Convert_OverloadedConstructors_ForwardInParameterAsLiveStorage()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                public static int Run()
                {
                    int value = 3;
                    var result = new Outer(ref value, in value);
                    return result.Value * 10 + value;
                }

                public sealed class Outer
                {
                    public int Value;
                    public Outer() { }
                    public Outer(ref int writer, in int alias)
                    {
                        var inner = new Inner(ref writer, alias);
                        Value = inner.Value;
                    }
                }

                public sealed class Inner
                {
                    public int Value;
                    public Inner() { }
                    public Inner(ref int writer, in int alias)
                    {
                        writer = 7;
                        Value = alias;
                    }
                }
            }
            """, 77);

    [TestMethod]
    [DataRow("in holder.Alias", "public ref readonly int Alias => ref values[0];")]
    [DataRow("holder.Alias", "public ref readonly int Alias => ref values[0];")]
    [DataRow("holder.Alias", "public ref int Alias => ref values[0];")]
    [DataRow("in holder.Alias()", "public ref readonly int Alias() => ref values[0];")]
    [DataRow("holder.Alias()", "public ref readonly int Alias() => ref values[0];")]
    public async Task Convert_OverloadedInConstructor_RejectsUnsupportedRefReturningStorage(
        string argument, string member)
    {
        var converter = CreateConverter($$"""
            public static class TestModule
            {
                public static Probe Run(Holder holder) => new Probe({{argument}});

                public sealed class Holder
                {
                    private int[] values = [1];
                    {{member}}
                }

                public sealed class Probe
                {
                    public Probe() { }
                    public Probe(in int value) { }
                }
            }
            """, out var compilation);

        var errors = compilation.GetDiagnostics().Where(static diagnostic =>
            diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static error => error.ToString())));

        var exception = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        Assert.Contains("requires a supported live location", exception.Message);
        Assert.AreEqual(argument, exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_OverloadedInConstructor_RejectsAFieldInsideValueStorage()
    {
        var converter = CreateConverter("""
            public static class TestModule
            {
                public static Probe Run(Holder holder) => new Probe(in holder.Value);

                public struct Holder { public int Value; }

                public sealed class Probe
                {
                    public Probe() { }
                    public Probe(in int value) { }
                }
            }
            """, out _);

        var exception = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        Assert.Contains("requires a supported live location", exception.Message);
        Assert.AreEqual("in holder.Value", exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }
}
