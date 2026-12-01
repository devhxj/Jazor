namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    [DataRow("int this[bool key] { get; init; }", "bool key", "[key] = 7", "object-literal indexer initialization")]
    [DataRow("void Add(in string key, int value);", "string key", "{ key, 7 }", "requires an instance Add(key, value) member")]
    [DataRow("void Add(string key, in int value);", "string key", "{ key, 7 }", "requires an instance Add(key, value) member")]
    public async Task StructuralInitializer_RejectsUnsupportedKeyOrByReferenceAdd(
        string member, string parameter, string initializer, string diagnostic)
    {
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile($$"""
            using System.Collections;
            using ECMAScript;

            [ECMAScript]
            public sealed record Values : IEnumerable
            {
                public extern {{member}}
                public extern IEnumerator GetEnumerator();
            }

            public static class M
            {
                public static Values Run({{parameter}}) => new Values { {{initializer}} };
            }
            """));
        Assert.Contains(diagnostic, failure.Message);
        var span = failure.SourceLocation.SourceSpan;
        var text = failure.SourceLocation.SourceTree!.GetText().ToString(span);
        Assert.AreEqual(initializer.StartsWith('[') ? "key" : initializer, text);
    }
}
