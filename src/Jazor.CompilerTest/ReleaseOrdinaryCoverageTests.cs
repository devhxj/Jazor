using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task ConditionalInvocation_SourceExtensionPreservesNullAndSkipsSideEffects()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public sealed class Counter
            {
                public int Value;
            }

            public static class CounterExtensions
            {
                extension(Counter counter)
                {
                    public int Read(int value) => counter.Value + value;
                    public int Current => counter.Value;
                    public void Write(int value) => counter.Value = value;
                }
            }

            public static class M
            {
                private static int calls;
                private static int Next() { calls++; return 3; }

                public static bool Run()
                {
                    Counter? missing = null;
                    int? noRead = missing?.Read(Next());
                    int? noCurrent = missing?.Current;
                    missing?.Write(Next());
                    if (noRead != null || noCurrent != null || calls != 0)
                        return false;

                    Counter present = new() { Value = 7 };
                    int? read = present?.Read(Next());
                    int? current = present?.Current;
                    present?.Write(Next());
                    return read == 10 && current == 7 && present.Value == 3 && calls == 2;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task ConditionalInvocation_HostMethodReceivesNestedPropertyReceiver()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;

            [ECMAScript]
            public sealed class Host
            {
                public extern Child Current { get; }
            }

            [ECMAScript]
            public sealed class Child
            {
                public extern int Add(int value);
            }

            public static class M
            {
                private static int calls;
                private static int Next() { calls++; return 3; }

                private static int? Read(Host? host) => host?.Current.Add(Next());

                public static bool Run(Host host)
                    => (Read(null) ?? -1) == -1 && calls == 0 && Read(host) == 10 && calls == 1;
            }
            """, null, Arguments: "[{ Current: { value: 7, Add(value) { return this.value + value; } } }]",
            Expected: "true"));
    [TestMethod]
    public async Task ImplicitFieldDefault_RejectsExternalValueStorageAtTheDeclaration()
    {
        const string source = """
            public static class Fixture
            {
                public sealed class Holder
                {
                    public System.Text.Rune Value;
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create("ImplicitExternalDefault", [tree],
            TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var converter = new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));

        var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);

        Assert.Contains("cannot be used for default value", failure.Message);
        Assert.AreEqual("Value", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }
}
