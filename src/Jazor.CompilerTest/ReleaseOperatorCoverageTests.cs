using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task StringEnumConversion_UsesDeclaredWireValue()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            using ECMAScript;
            public static class M
            {
                [String]
                public enum Mode
                {
                    [ECMAScriptName("readonly")] ReadOnly = 7
                }
                public static Mode Run() => (Mode)7.25;
            }
            """, null, Expected: "\"readonly\""));

    [TestMethod]
    [DataRow("(Mode)integer", "int integer")]
    [DataRow("(Mode)floating", "double floating")]
    [DataRow("(Mode)19", "")]
    public Task StringEnumConversion_ReportsMissingWireValue(string expression, string parameter)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, $$"""
            using ECMAScript;
            public static class M
            {
                [String]
                public enum Mode { ReadOnly = 7 }
                public static Mode Run({{parameter}}) => {{expression}};
            }
            """, "requires a compile-time constant with a declared member mapping"));

    [TestMethod]
    public Task NullableCharacterConversion_UnwrapsOrThrowsForMissingCodeUnit()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            public static class M
            {
                private static char Read(char? value) => (char)value;
                public static bool Run()
                {
                    if (Read('x') != 'x') return false;
                    try { return Read(null) == 'x'; }
                    catch { return true; }
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task CheckedCharacterConversion_RejectsDecimalCarrierAtAuthoredCast()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            public static class M
            {
                public static char Run(decimal value) => checked((char)value);
            }
            """, "to char is not supported"));

    [TestMethod]
    public Task CheckedCharacterConversion_PreservesEnumAndFractionalInput()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            public static class M
            {
                public enum Code : uint { Letter = 65 }
                private static char FromEnum(Code value) => checked((char)value);
                private static char FromDouble(double value) => checked((char)value);
                public static bool Run() => FromEnum(Code.Letter) == 'A' && FromDouble(66.75) == 'B';
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task GenericWitnesses_ForwardDefaultAndDoubleAddition()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System.Numerics;
            public static class M
            {
                private static T AddToDefault<T>(T value) where T : IAdditionOperators<T, T, T>
                    => default(T) + value;
                private static T Forward<T>(T value) where T : IAdditionOperators<T, T, T>
                    => AddToDefault(value);
                public static bool Run() => Forward(2.25) == 2.25;
            }
            """, null, Expected: "true"));

    [TestMethod]
    public async Task GenericWitnesses_DecimalAdditionUsesRuntimeMapping()
    {
        var script = await Compile("""
            using System.Numerics;
            public static class M
            {
                private static T Add<T>(T left, T right) where T : IAdditionOperators<T, T, T> => left + right;
                public static decimal Run() => Add(2m, 3m);
            }
            """);
        Assert.Contains("./clr/System/DecimalModule.js", script);
        Assert.Contains("($left, $right) =>", script);
    }

    [TestMethod]
    public Task GenericWitnesses_RejectSourceOperatorWithoutRuntimeCarrier()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System;
            using System.Numerics;
            public static class M
            {
                private static T Add<T>(T left, T right) where T : IAdditionOperators<T, T, T> => left + right;
                public static void Run(Number value) => _ = Add(value, value);
            }
            public readonly struct Number : IAdditionOperators<Number, Number, Number>
            {
                public static Number operator +(Number left, Number right) => left;
            }
            """, "has no supported implementation for 'Number'"));

    [TestMethod]
    public Task GenericWitnesses_RejectOpenDefaultFromPublicCaller()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            public static class M
            {
                private static T Zero<T>() => default;
                public static T Run<T>() => Zero<T>();
            }
            """, "require a closed type argument"));

    [TestMethod]
    [DataRow("T[]")]
    [DataRow("Outer<T>.Nested")]
    public Task GenericWitnesses_RejectConstructedOpenDefaultFromPublicCaller(string type)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, $$"""
            public static class M
            {
                public class Outer<T>
                {
                    public class Nested { }
                }
                private static TValue Zero<TValue>() => default;
                public static void Run<T>() => _ = Zero<{{type}}>();
            }
            """, "require a closed type argument"));

    [TestMethod]
    public Task DynamicAwait_ReportsMissingRuntimeBinder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(106, """
            using System.Threading.Tasks;
            public static class M
            {
                public static async Task<int> Run(dynamic value) => await value;
            }
            """, "Dynamic await requires the C# runtime binder"));

    [TestMethod]
    public Task LiftedBigIntegerUnaryPlus_PreservesValuesAndMissingOperands()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(60, """
            using System.Numerics;
            public static class M
            {
                public static bool Run()
                {
                    BigInteger? value = (BigInteger)9007199254740993L;
                    BigInteger? missing = null;
                    return +value == value && +missing == null;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task NullableCharacterConversion_PreservesNullableCodeUnit()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            public static class M
            {
                public static bool Run()
                {
                    char? missing = null;
                    char? fromNull = (char?)missing;
                    char? wrapped = (char?)(unchecked((int?)65537));
                    char? value = (char?)'A';
                    return fromNull == null && value == 'A' && wrapped == '\u0001';
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task NullableCharacterConversion_CheckedDoubleOverflowThrows()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            public static class M
            {
                public static char? Run(double? value) => checked((char?)value);
            }
            """, null, Arguments: "[65536.75]", Error: "OverflowException"));

    [TestMethod]
    public Task LiftedOperators_RejectExternalRuntimeValueUpdate()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(63, """
            public static class M
            {
                public static Number? Run(Number? value) => value++;
            }
            public readonly struct Number
            {
                public static Number operator ++(Number value) => value;
            }
            """, "Lifted update requires an implemented nullable operator protocol"));

    [TestMethod]
    public Task LiftedOperators_RejectExternalRuntimeValueCompoundAssignment()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(64, """
            public static class M
            {
                public static Number? Run(Number? value) => value += value;
            }
            public readonly struct Number
            {
                public static Number operator +(Number left, Number right) => left;
            }
            """, "Lifted compound assignment requires an implemented nullable operator protocol"));

    [TestMethod]
    public Task LiftedOperators_RejectUnsupportedConversionBeforeWriteback()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(64, """
            public static class M
            {
                public static Number? Run(Number? value) => value += 1;
            }
            public readonly struct Number
            {
                public static Other operator +(Number left, int right) => default;
                public static implicit operator Number(Other value) => default;
            }
            public readonly struct Other { }
            """, "Lifted compound assignment requires an implemented nullable conversion protocol"));

    [TestMethod]
    public async Task InstanceOperators_RejectCompoundAssignmentWithoutMutationProtocol()
    {
        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(() => Compile("""
            public static class M
            {
                public static int Run(Counter value) { value += 1; return value.Count; }
            }
            public sealed class Counter
            {
                public int Count;
                public void operator +=(int amount) { Count += amount; }
            }
            """));
        Assert.Contains("Instance update and compound-assignment operators require a separate mutation protocol", error.Message);
        Assert.AreEqual("syntax-audit.cs", error.SourceLocation.SourceTree!.FilePath);
    }

    [TestMethod]
    public Task GenericWitnesses_RejectAConstrainedOperatorInsideNestedFunction()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System;
            using System.Numerics;
            public static class M
            {
                private static Func<T> Add<T>(T left, T right) where T : IAdditionOperators<T, T, T>
                    => () => left + right;
                public static int Run() => Add(2, 3)();
            }
            """, "requires a concrete generic runtime implementation"));

    [TestMethod]
    public Task GenericWitnesses_AdjacentLocalDelegateDoesNotCaptureDifferentLocal()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(55, """
            using System;
            public static class M
            {
                private readonly struct Value
                {
                    public readonly int Number;
                    public Value(int number) => Number = number;
                }

                private static Func<int> Read<T>(T value)
                {
                    Func<int> result = () => 7;
                    Func<object> unrelated = () => value;
                    return result;
                }

                public static int Run() => Read(new Value(3))();
            }
            """, null, Expected: "7"));
}
