using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    [DataRow("string[]", false)]
    [DataRow("int[]", true)]
    [DataRow("string", true)]
    [DataRow("List<string>", true)]
    public async Task IndexedSelector_ComparesNestedArrayAndScalarShapes(string nestedType, bool allowed)
    {
        var source = $$"""
            using System;
            using System.Collections.Generic;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg2")]
                public static extern string Select<T, TValue>(
                    T source, [ECMAScriptPropertyPath(ArrayIndices = true)] Func<T, TValue> selector);
            }

            public static class M
            {
                public sealed record Root(First[] Items);
                public sealed record First(string[] Payload, Second[] Next);
                public sealed record Second({{nestedType}} Payload, Second[] Next);

                public static string Run(Root root) =>
                    Host.Select(root, value => value.Items[0].Next[1].Payload);
            }
            """;

        if (allowed)
        {
            var script = await Compile(source);
            Assert.Contains("\"Items[0].Next[1].Payload\"", script);
            return;
        }

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile(source));
        Assert.Contains("array type already traversed", failure.Message);
        Assert.Contains("value.Items[0].Next[1].Payload",
            failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }
}
