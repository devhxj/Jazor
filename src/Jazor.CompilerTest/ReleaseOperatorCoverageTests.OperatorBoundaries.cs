namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_LiftedIntegralBitwiseOperators_KeepUnsignedValuesAndMissingOperands()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static uint? And(uint? left, uint? right) => left & right;
                private static uint? Or(uint? left, uint? right) => left | right;
                private static uint? Xor(uint? left, uint? right) => left ^ right;
                private static bool Equal(bool value, bool? other) => value == other;
                private static bool LiteralLeft(bool? value) => false != value;

                public static int Run()
                {
                    int result = 0;
                    if (And(0x80000000u, uint.MaxValue) == 0x80000000u && And(1u, null) is null) result += 1;
                    if (Or(0x80000000u, 1u) == 0x80000001u && Or(null, 1u) is null) result += 2;
                    if (Xor(uint.MaxValue, 1u) == 0xfffffffeu && Xor(null, null) is null) result += 4;
                    if (Equal(false, false) && !Equal(false, null) &&
                        !LiteralLeft(false) && LiteralLeft(null) && LiteralLeft(true)) result += 8;
                    return result;
                }
            }
            """, 15);

    [TestMethod]
    public Task Convert_CharacterCasts_PreserveCodeUnitsAndScopedOverflow()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                public enum Small : ushort { Letter = 65 }
                public enum Wide : ulong { Letter = 9007199254741058UL }
                private static char? WrapCharacter(char value) => (char?)value;
                private static char? PassCharacter(char? value) => (char?)value;
                private static char? FromNumber(double value) => (char?)value;
                private static char ReadNumber(int? value) => checked((char)value);
                private static char CheckedSmall(Small value) { checked { return (char)value; } }
                private static char UncheckedWide(Wide value) { unchecked { return (char)value; } }

                public static int Run()
                {
                    int result = 0;
                    if (WrapCharacter('A') == 'A' && PassCharacter(null) is null && PassCharacter('B') == 'B') result += 1;
                    if (FromNumber(67.75) == 'C' && ReadNumber(68) == 'D') result += 2;
                    if (CheckedSmall(Small.Letter) == 'A' && UncheckedWide(Wide.Letter) == 'B') result += 4;
                    try { _ = ReadNumber(null); }
                    catch { result += 8; }
                    try { _ = ReadNumber(65536); }
                    catch { result += 16; }
                    return result;
                }
            }
            """, 31);

    [TestMethod]
    public Task Convert_SourceConditionalOperators_RespectTruthAndOperandEvaluation()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static int trace;
                public sealed class Gate
                {
                    public int Value;
                    public static bool operator true(Gate value) { trace = trace * 10 + 1; return value.Value == 1; }
                    public static bool operator false(Gate value) { trace = trace * 10 + 2; return value.Value == 0; }
                    public static Gate operator &(Gate left, Gate right) { trace = trace * 10 + 4; return right; }
                    public static Gate operator |(Gate left, Gate right) { trace = trace * 10 + 5; return right; }
                }

                private static Gate Right()
                {
                    trace = trace * 10 + 3;
                    return new Gate { Value = 9 };
                }

                public static int Run()
                {
                    var no = new Gate { Value = 0 };
                    var yes = new Gate { Value = 1 };
                    int result = 0;
                    var gate = no && Right();
                    if (gate == no && trace == 2) result += 1;
                    trace = 0;
                    gate = yes && Right();
                    if (gate.Value == 9 && trace == 234) result += 2;
                    trace = 0;
                    gate = yes || Right();
                    if (gate == yes && trace == 1) result += 4;
                    trace = 0;
                    gate = no || Right();
                    if (gate.Value == 9 && trace == 135) result += 8;
                    return result;
                }
            }
            """, 15);

    [TestMethod]
    public Task Convert_LiftedBigIntegerOperators_PreserveShiftCountsAndWriteback()
        => AssertRuntimeResult("""
            using System.Numerics;

            public static class TestModule
            {
                private static BigInteger? Shift(BigInteger? value, int? count) => value << count;
                private static BigInteger? Compound(BigInteger? value, BigInteger? other)
                {
                    value += other;
                    return value;
                }

                public static int Run()
                {
                    BigInteger? negative = (BigInteger)(-5);
                    int result = 0;
                    if (Shift(negative, 3) == (BigInteger)(-40) &&
                        Shift(negative, -1) == (BigInteger)(-3)) result += 1;
                    if (Shift(null, 3) is null && Shift(negative, null) is null) result += 2;
                    if (~negative == (BigInteger)4 && !((negative ?? (BigInteger)0) >= (BigInteger)0)) result += 4;
                    if (Compound(negative, (BigInteger)8) == (BigInteger)3 && Compound(negative, null) is null) result += 8;
                    return result;
                }
            }
            """, 15);
}
