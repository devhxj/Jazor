namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task RuntimeFieldNames_PreserveInheritedInstanceAliasesAndSeparateStaticAliases()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;

            public static class M
            {
                public class Base
                {
                    [ECMAScriptName("value")]
                    internal int Original = 40;

                    [ECMAScriptName("counter")]
                    public static int Count = 1;
                }

                public sealed class Derived : Base
                {
                    [ECMAScriptName("value")]
                    public int Extra = 2;

                    [ECMAScriptName("counter")]
                    public int Current = 3;
                }

                public static int Run()
                {
                    var reading = new Derived();
                    return reading.Original * reading.Extra + Base.Count + reading.Current;
                }
            }
            """, null, Expected: "84"));

    [TestMethod]
    public Task RuntimeMethodNames_ExpandDirectRecordInlineWithoutPrototypeDispatch()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;
            public static class M
            {
                public sealed record Reading(int Value)
                {
                    [ECMAScriptInline("__arg1.Value + __arg2")]
                    public extern int Add(int increment);
                }

                public static int Run() => new Reading(40).Add(2);
            }
            """, null, Expected: "42"));

    [TestMethod]
    public async Task RuntimeMethodNames_RejectConditionalInterfaceDispatchOnAnErasedRecord()
    {
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(
            () => Compile("""
                #nullable enable
                public static class M
                {
                    public interface IReading { int Read(); }

                    public sealed record Reading(int Value) : IReading
                    {
                        public int Read() => Value;
                    }

                    public static int? Run(Reading? value) => ((IReading?)value)?.Read();
                }
                """));

        StringAssert.Contains(failure.Message, "record", StringComparison.OrdinalIgnoreCase);
        StringAssert.Contains(failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan),
            "Read()", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RuntimeMethodNames_RejectConditionalInterfaceDispatchOnABoxedNullableRecordStruct()
    {
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(
            () => Compile("""
                #nullable enable
                public static class M
                {
                    public interface IReading { int Read(); }

                    public readonly record struct Reading(int Value) : IReading
                    {
                        public int Read() => Value;
                    }

                    public static int? Run(Reading? value) => ((IReading?)value)?.Read();
                }
                """));

        StringAssert.Contains(failure.Message, "record", StringComparison.OrdinalIgnoreCase);
        StringAssert.Contains(failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan),
            "Read()", StringComparison.Ordinal);
    }

    [TestMethod]
    public Task RuntimeOverrideNames_AllowTheSameExplicitSlotOnAnOverride()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;
            public static class M
            {
                public class Base
                {
                    [ECMAScriptName("readSlot")]
                    public virtual int Read() => 1;
                }

                public sealed class Derived : Base
                {
                    [ECMAScriptName("readSlot")]
                    public override int Read() => 42;
                }

                public static int Run()
                {
                    Base value = new Derived();
                    return value.Read();
                }
            }
            """, null, Expected: "42"));

    [TestMethod]
    public Task RuntimeMethodNames_DistinguishClosedCallsToUnconfiguredModuleOverloads()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;

            [ECMAScriptModule("app.mjs")]
            public static class M
            {
                private static int Read(int value) => value * 10;
                private static int Read(string value) => value.Length;

                [ECMAScriptName("readFlag")]
                private static int Read(bool value) => value ? 8 : 0;

                public static int Run() => Read(4) + Read("abc") + Read(true);
            }
            """, null, Expected: "51"));
}
