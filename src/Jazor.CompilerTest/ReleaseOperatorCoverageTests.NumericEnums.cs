namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public Task Convert_NumericEnumCasts_PreserveWidthSignednessAndOverflow()
        => AssertRuntimeResult("""
            public static class TestModule
            {
                public enum Wide : long { }
                public enum UnsignedWide : ulong { }
                public enum Signed : sbyte { }
                public enum Unsigned : byte { }

                private static Signed ToSigned(Wide value) => unchecked((Signed)value);
                private static Wide Widen(Signed value) => (Wide)value;
                private static UnsignedWide ChangeSign(Wide value) => unchecked((UnsignedWide)value);
                private static Unsigned CheckNarrow(Wide value) => checked((Unsigned)value);
                private static UnsignedWide CheckSign(Wide value) => checked((UnsignedWide)value);
                private static char CheckCharacter(Wide value) => checked((char)value);

                public static int Run()
                {
                    var narrowed = ToSigned((Wide)9007199254741247L);
                    int result = (int)narrowed == -1 ? 1 : 0;
                    if (Widen(narrowed) == (Wide)(-1L)) result += 2;
                    if (ChangeSign((Wide)(-1L)) == (UnsignedWide)ulong.MaxValue) result += 4;
                    if (CheckNarrow((Wide)255L) == (Unsigned)255) result += 8;
                    try { _ = CheckNarrow((Wide)256L); }
                    catch { result += 16; }
                    try { _ = CheckSign((Wide)(-1L)); }
                    catch { result += 32; }
                    if (CheckCharacter((Wide)65L) == 'A') result += 64;
                    try { _ = CheckCharacter((Wide)65536L); }
                    catch { result += 128; }
                    return result;
                }
            }
            """, 255);
}
