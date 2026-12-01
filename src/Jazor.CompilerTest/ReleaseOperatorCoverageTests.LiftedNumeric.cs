namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_LiftedBuiltInOperators_PreserveNullWidthAndEvaluationOrder()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static int calls;
                private static int? Left(int? value) { calls = calls * 10 + 1; return value; }
                private static int? Right(int? value) { calls = calls * 10 + 2; return value; }
                private static bool? Not(bool? value) => !value;
                private static bool? And(bool? left, bool? right) => left & right;
                private static bool? Or(bool? left, bool? right) => left | right;
                private static bool? Xor(bool? left, bool? right) => left ^ right;
                private static uint? Shift(uint? left, int? count) => left >> count;

                private static uint? Complement(uint? value) => ~value;
                private static uint? BitwiseOr(uint? left, uint? right) => left | right;
                private static long? Positive(long? value) => +value;
                private static long? Mixed(long? left, int? right) => checked(left + right);
                private static double? Fraction(double? left, int? right) => left / right;

                public static int Run()
                {
                    int result = 0;
                    int? missing = Left(null);
                    calls = 0;
                    if (Left(missing) + Right(2) is null && calls == 12) result += 1;
                    if (Left(int.MaxValue) + Right(1) == int.MinValue) result += 2;
                    if (-missing is null && ~missing is null && +missing is null) result += 4;
                    if (!(missing <= Right(0)) && missing == Left(null) && missing != Right(0)) result += 8;
                    if (Shift(0x80000000u, 33) == 0x40000000u && Shift(null, 1) is null) result += 16;
                    if (Not(null) is null && Not(false) == true) result += 32;
                    if (And(null, false) == false && And(null, true) is null &&
                        Or(true, null) == true && Or(false, null) is null &&
                        Xor(true, false) == true && Xor(null, false) is null) result += 64;
                    if (Complement(0u) == uint.MaxValue && BitwiseOr(0x80000000u, 1u) == 0x80000001u &&
                        Positive(9007199254740993L) == 9007199254740993L) result += 128;
                    if (Mixed(9007199254740993L, 2) == 9007199254740995L && Mixed(5L, null) is null &&
                        Fraction(5d, 2) == 2.5d && Fraction(null, 0) is null) result += 256;
                    try { _ = Mixed(long.MaxValue, 1); }
                    catch { result += 512; }
                    return result;
                }
            }
            """, 1023);
}
