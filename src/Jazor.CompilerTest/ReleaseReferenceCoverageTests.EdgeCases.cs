namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task ConstructorInArguments_SnapshotValueReturningInvocationBeforeLaterMutation()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                private static int slot;
                private static int Read() => slot;
                public sealed class Reader
                {
                    public int Value;
                    public Reader(in int value, int ignored) => Value = value;
                    public Reader(string unused) => Value = -1;
                }
                public static int Run()
                {
                    slot = 5;
                    return new Reader(Read(), slot = 8).Value;
                }
            }
            """, null, Expected: "5"));

    [TestMethod]
    [DataRow("System.Runtime.CompilerServices.Unsafe.AsRef<int>(in slot)")]
    [DataRow("span[0]")]
    public Task ConstructorInArguments_RejectUnsupportedLiveLocation(string expression)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, $$"""
            public static class M
            {
                public sealed class Reader
                {
                    public int Value;
                    public Reader(in int value, int ignored) => Value = value;
                    public Reader(string unused) => Value = -1;
                }
                public static int Run(int slot, System.ReadOnlySpan<int> span) => new Reader({{expression}}, 0).Value;
            }
            """, "This constructor reference argument requires a supported live location"));

    [TestMethod]
    public Task ConstructorInArguments_ReadThroughParameterFieldAndIndexedLocations()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                private static int trace;

                public sealed class Box
                {
                    public int Value;
                }

                public sealed class Reader
                {
                    public int Value;
                    public Reader(in int value, int ignored) { Value = value; }
                    public Reader(string unused) { Value = -1; }
                }

                private static int Index() { trace = trace * 10 + 1; return 0; }
                private static int Replace(Box box) { box.Value = 9; return 0; }
                private static int Replace(int[] array) { trace = trace * 10 + 2; array[0] = 11; return 0; }
                private static int ReadParameter(int initial)
                {
                    Reader reader = new(initial, initial = 8);
                    return reader.Value;
                }

                public static bool Run()
                {
                    Box box = new() { Value = 3 };
                    int[] array = [5];
                    var field = new Reader(box.Value, Replace(box));
                    var element = new Reader(array[Index()], Replace(array));
                    return ReadParameter(2) == 8 && field.Value == 9 && element.Value == 11 && trace == 12;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task ConstructorRefArguments_PreserveAliasingAcrossParenthesizedLocation()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public sealed class Pair
                {
                    public int Value;
                    public Pair(ref int first, ref int second)
                    {
                        first = 12;
                        Value = second;
                        second += 3;
                    }

                    public Pair(string unused) { Value = -1; }
                }

                public static bool Run()
                {
                    int value = 5;
                    var pair = new Pair(ref (value), ref value);
                    return value == 15 && pair.Value == 12;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task RuntimeIndexer_FromEndAssignmentUsesTheAuthoredSetterAndLength()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public sealed class Buffer
                {
                    private int value;
                    public int Length => 4;
                    public int this[int index]
                    {
                        get => value + index;
                        set => this.value = 10 * index + value;
                    }
                }

                public static bool Run()
                {
                    var buffer = new Buffer();
                    buffer[^2] = 7;
                    return buffer[^1] == 30;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task RuntimeMethodGroup_AdaptsOptionalParameterBeforeInvokingHost()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System;
            using ECMAScript;

            [ECMAScript]
            public sealed class Host
            {
                public extern int Read([ECMAScriptOptional] int? value);
            }

            public static class M
            {
                public static bool Run(Host host)
                {
                    Func<int?, int> read = host.Read;
                    return read(null) == 10 && read(0) == 20;
                }
            }
            """, null, Arguments: "[{ Read(value) { return arguments.length !== 1 ? -1 : value === undefined ? 10 : 20 + value; } }]",
            Expected: "true"));

    [TestMethod]
    public Task ConstructorOutArguments_WriteDeclarationBeforeLeavingOtherLocationUntouched()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public sealed class Writer
                {
                    public Writer(out int first, out int other) { first = 12; other = 5; }
                    public Writer(string unused) { }
                }

                public static bool Run()
                {
                    int unrelated = 9;
                    _ = new Writer(out int declared, out _);
                    return declared == 12 && unrelated == 9;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task ConstructorInArguments_PassConstAndExplicitLocationWithTheirOwnValueRules()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public sealed class Reader
                {
                    public int Value;
                    public Reader(in int value, int ignored) { Value = value; }
                    public Reader(string unused) { Value = -1; }
                }

                public static bool Run()
                {
                    const int constant = 12;
                    int location = 5;
                    var copied = new Reader(constant, 0);
                    var live = new Reader(in (location), location = 8);
                    return copied.Value == 12 && live.Value == 8;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task RuntimeFieldNames_AllocateSeparateStorageForAHiddenInstanceField()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public class Base
                {
                    private int occupied;
                    public int Value;
                    public void SetBase() { occupied = 1; Value = occupied + 2; }
                }

                public sealed class Derived : Base
                {
                    public new int Value;
                }

                public static bool Run()
                {
                    var child = new Derived { Value = 8 };
                    child.SetBase();
                    return child.Value == 8 && ((Base)child).Value == 3;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task HostOptionalResults_DistinguishResultNormalizationFromArgumentOmission()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System;
            using ECMAScript;

            [ECMAScript]
            public sealed class Host
            {
                [ECMAScriptOptional]
                public extern int? Read(int marker = 1);
            }

            public static class M
            {
                public static bool Run(Host host)
                {
                    Func<int, int?> read = host.Read;
                    return host.Read() == null && read(0) == null && read(3) == 0;
                }
            }
            """, null, Arguments: "[{ Read(marker) { return marker === 3 ? 0 : undefined; } }]",
            Expected: "true"));

}
