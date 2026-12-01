namespace Jazor.CompilerTest;

public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task TypedRecordPatterns_UseStaticIdentityAndPreserveSourceReads()
    {
        await AssertJavaScriptAsync("""
            public sealed record Row(int Value);
            public readonly record struct Cell(int Value);
            private static int reads;
            private static T Read<T>(T value) { reads++; return value; }

            public static int Run(bool hasValue)
            {
                reads = 0;
                Row row = hasValue ? new Row(7) : null;
                Cell? cell = hasValue ? new Cell(2) : null;
                int direct = Read(row) is Row ? 100 : 0;
                int pattern = Read(row) switch { Row capture => capture.Value * 10, _ => 0 };
                int cast = (Read(row) as Row)?.Value ?? 0;
                int nullable = Read(cell) is Cell selected ? selected.Value : 0;
                return direct + pattern + cast + nullable + reads;
            }
            """, """
            assert.equal(Run(true), 183);
            assert.equal(Run(false), 4);
            """);
    }
}
