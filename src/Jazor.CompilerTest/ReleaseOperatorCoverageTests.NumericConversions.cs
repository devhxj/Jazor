namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_NumericConversions_ShareClrRoundingAcrossDirectAndCompoundPaths()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                public sealed class Delta
                {
                    public static long operator +(float value, Delta delta)
                        => (double)value == 4611686568183201792d ? 3L : 1L;
                }

                public sealed class CharacterDelta
                {
                    public static char operator +(decimal value, CharacterDelta delta)
                        => value == 65m ? 'B' : 'C';
                }

                private static float Implicit(long value) => value;
                private static float Explicit(ulong value) => (float)value;
                private static float? Nullable(long? value) => value;

                public static int Run()
                {
                    const long midpointNeighbor = 4611686293305294849L;
                    int result = 0;
                    if ((double)Implicit(midpointNeighbor) == 4611686568183201792d) result += 1;
                    if ((double)Explicit(9223372586610589697UL) == 9223373136366403584d) result += 2;
                    if (Nullable(null) is null && Nullable(midpointNeighbor) == Implicit(midpointNeighbor)) result += 4;
                    long wide = midpointNeighbor;
                    wide += new Delta();
                    if (wide == 3L) result += 8;
                    char letter = 'A';
                    letter += new CharacterDelta();
                    if (letter == 'B') result += 16;
                    return result;
                }
            }
            """, 31);
}
