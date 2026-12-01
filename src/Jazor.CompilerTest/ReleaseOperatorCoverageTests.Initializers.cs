namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task HostNestedIndexerInitializer_AppliesOneReadToTheExistingElement()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System;
            using ECMAScript;

            [ECMAScript]
            public sealed class Entry
            {
                public int Value { get; set; }
            }

            [ECMAScript]
            public sealed class EntryTable
            {
                public extern Entry this[int index] { get; }
            }

            public static class M
            {
                public static int Run(Action install)
                {
                    install();
                    int indexReads = 0;
                    int Index() => ++indexReads;
                    var actual = new EntryTable { [Index()] = { Value = 7 } };
                    return actual[1].Value * 10 + indexReads;
                }
            }
            """, null,
            Arguments: "[() => { globalThis.EntryTable = class { constructor() { this[1] = { Value: 0 }; } }; }]", Expected: "71"));
}
