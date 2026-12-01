namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_DeconstructionNumericSlots_PreserveCharacterNullableAndFloatConversions()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                private static (char letter, int? value, int large) Values(int? value)
                    => (letter: 'A', value: value, large: 16777217);
                private static (char? value, long large, float fraction) MoreValues(char? value)
                    => (value: value, large: 9007199254740993L, fraction: 1.25f);

                private static (long, ulong, long) WideValues()
                    => (4611686293305294849L, 9223372586610589697UL, -4611686293305294849L);

                public static int Run()
                {
                    int code;
                    long? wide;
                    float rounded;
                    (code, wide, rounded) = Values(5);
                    int result = code == 65 && wide == 5L && rounded == 16777216f ? 1 : 0;
                    (code, wide, rounded) = Values(null);
                    if (wide is null) result += 2;
                    long? nullableCode;
                    double number;
                    double fraction;
                    (nullableCode, number, fraction) = MoreValues('Z');
                    if (nullableCode == 90L && number == 9007199254740992d && fraction == 1.25d) result += 4;
                    (nullableCode, number, fraction) = MoreValues(null);
                    if (nullableCode is null) result += 8;
                    float signed;
                    float unsigned;
                    float negative;
                    (signed, unsigned, negative) = WideValues();
                    if (signed == 4611686568183201792d && unsigned == 9223373136366403584d &&
                        negative == -4611686568183201792d) result += 16;
                    return result;
                }
            }
            """, 31);
}
