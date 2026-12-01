namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task ConditionalArrayRead_SkipsFromEndIndexForMissingReceiver()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                private static int reads;
                private static int Next() { reads++; return 1; }
                private static int? Read(int[] values) => values?[^Next()];
                public static bool Run() =>
                    Read(null) == null && reads == 0 && Read([4, 7]) == 7 && reads == 1;
            }
            """, null, Expected: "true"));

    [TestMethod]
    [DataRow("ref")]
    [DataRow("ref readonly")]
    public Task AnonymousFunction_RejectsByReferenceReturn(string modifier)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, $$"""
            public static class M
            {
                private static int slot;
                public static int Run()
                {
                    var read = {{modifier}} int () => ref slot;
                    return 0;
                }
            }
            """, "Source ref returns require a storage-location protocol"));

    [TestMethod]
    public Task NullableCharacter_UsesLexicalOverflowContextAndPreservesNull()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(33, """
            public static class M
            {
                private static char Read(char? value) => (char)value;
                private static char? Wrap(long? value)
                {
                    checked
                    {
                        return unchecked((char?)value);
                    }
                }
                public static bool Run() => Read('A') == 'A' &&
                    Wrap(9007199254741058L) == 'B' && Wrap(null) == null;
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task StaticModulePropertyCompoundAssignment_ReadsBeforeRightAndWritesOnce()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(64, """
            public static class M
            {
                private static int trace;
                private static int Value
                {
                    get { trace = trace * 10 + 1; return 4; }
                    set { trace = trace * 10 + (value == 7 ? 3 : 9); }
                }
                private static int Right() { trace = trace * 10 + 2; return 3; }
                public static int Run() => (Value += Right()) * 1000 + trace;
            }
            """, null, Expected: "7123"));
}
