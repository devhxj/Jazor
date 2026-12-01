using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ReleaseReferenceBindingTests
{
    [TestMethod]
    public Task MappedInstanceMethodGroups_CaptureReceiversAndPreserveDelegateArity()
        => AstConverterRangeIndexerTests.RunModuleAsync(
            """
            using System;

            public static class TestModule
            {
                private static int reads;
                private static string Read(string value)
                {
                    reads++;
                    return value;
                }

                public static int[] Run()
                {
                    reads = 0;
                    string value = "b";
                    Func<string, int> compare = Read(value).CompareTo;
                    Func<string, bool> equal = value.Equals;
                    value = "x";
                    return [compare("a"), compare("c"), equal("b") ? 1 : 0, equal("x") ? 1 : 0, reads];
                }
            }
            """,
            """
            import assert from "node:assert/strict";
            import { Run } from "./scenario.mjs";
            globalThis.__jazorTest("Mapped groups capture their receiver once", () => {
                assert.deepEqual(Run(), [1, -1, 1, 0, 1]);
            });
            """);

    [TestMethod]
    public Task ClrOverrideMethodGroups_DispatchThroughTheCapturedSourceReceiver()
        => AstConverterRangeIndexerTests.RunModuleAsync(
            """
            using System;

            public static class TestModule
            {
                public class Base
                {
                    public override int GetHashCode() => 17;
                    public override string ToString() => "base";
                }

                public sealed class Derived : Base
                {
                    private event Func<int> Changed;

                    public override int GetHashCode() => 31;
                    public override string ToString() => "derived";

                    public Func<int> BaseHash() => base.GetHashCode;
                    public Func<string> BaseName() => base.ToString;

                    public bool RemoveSavedBaseHandler()
                    {
                        Changed += BaseHash();
                        Changed -= base.GetHashCode;
                        return Changed is null;
                    }
                }

                public static string Run()
                {
                    Derived derived = new();
                    Base target = derived;
                    Func<int> hash = target.GetHashCode;
                    Func<string> name = target.ToString;
                    target = new Base();
                    return name() + ":" + hash() + ":" + derived.BaseName()() + ":" + derived.BaseHash()()
                        + (derived.RemoveSavedBaseHandler() ? ":removed" : ":retained");
                }
            }
            """,
            """
            import assert from "node:assert/strict";
            import { Run } from "./scenario.mjs";
            globalThis.__jazorTest("Source override groups preserve virtual and base dispatch", () => {
                assert.equal(Run(), "derived:31:base:17:removed");
            });
            """);

    [TestMethod]
    public async Task VueGenericSlots_KeepThePropsPlaceholderWhenSlotsAreATypeParameter()
    {
        var converter = ReferenceConverter("""
            using ECMAScript;
            using static ECMAScript.Vue;

            public static class M
            {
                public static IVNode Run<TSlots>(IVueSlotComponent<TSlots> component, TSlots slots)
                    where TSlots : VueSlots
                    => H<TSlots>(component, slots);
            }
            """);

        var script = (await converter.Convert())!.ToKnRECMAScript();

        Assert.Contains("h(component, null, slots)", script);
    }

    [TestMethod]
    public async Task RuntimeOverrides_ReportConflictingNamesAtTheOverrideDeclaration()
    {
        var converter = ReferenceConverter("""
            using ECMAScript;
            public static class M
            {
                public class Base
                {
                    [ECMAScriptName("boundRead")]
                    public virtual int Read() => 7;
                }

                public class Derived : Base
                {
                    [ECMAScriptName("otherRead")]
                    public override int Read() => 9;
                }

                public static int Run() => new Derived().Read();
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        Assert.Contains("must use dispatch slot 'boundRead'", error.Message);
        Assert.AreEqual("Read", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ClassicExtensionMethodGroups_BindReceiverOnASeparateStaticOwner()
    {
        var converter = ReferenceConverter("""
            using System;
            namespace Helpers
            {
                public static class NumberExtensions
                {
                    public static int Transform(this string value, int factor) => value.Length * factor;
                }
            }

            namespace App
            {
                using Helpers;
                public static class M
                {
                    public static int Run(string number)
                    {
                        Func<int, int> transform = number.Transform;
                        return transform(3);
                    }
                }
            }
            """, "App.M");

        var script = (await converter.Convert())!.ToKnRECMAScript();

        Assert.Contains("NumberExtensions.Transform.bind(null, number)", script);
        Assert.Contains("return Math.imul(value.length, factor)", script);
        Assert.Contains("return transform(3)", script);
    }

    [TestMethod]
    public async Task ClassicExtensionMethodGroups_BindTheModuleLocalDeclaration()
    {
        var converter = ReferenceConverter("""
            using System;

            public static class M
            {
                public static int Transform(this string value, int factor) => value.Length * factor;

                public static int Run(string value)
                {
                    Func<int, int> transform = value.Transform;
                    return transform(3);
                }
            }
            """);

        var script = (await converter.Convert())!.ToKnRECMAScript();

        Assert.Contains("Transform.bind(null, value)", script);
        Assert.Contains("return transform(3)", script);
    }

    private static AstConverter ReferenceConverter(string source, string module = "M")
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "binding-scenario.cs");
        var compilation = CSharpCompilation.Create(
            "ReferenceBindingScenarios", [tree],
            [.. TestMetadataReferences.Net11,
                MetadataReference.CreateFromFile(typeof(ECMAScript.Number).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(ECMAScript.Vue).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errors = compilation.GetDiagnostics().Where(static item => item.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static item => item.ToString())));
        return new AstConverter(compilation.GetTypeByMetadataName(module)!, compilation.GetSemanticModel(tree));
    }

    [TestMethod]
    public async Task RuntimeTypeTokens_KeepArrayTokenAndRejectErasedRecordIdentity()
    {
        var arrays = ReferenceConverter("""
            public static class M
            {
                public static System.Type Run() => typeof(int[]);
            }
            """);
        var script = (await arrays.Convert())!.ToKnRECMAScript();
        Assert.Contains("return Array;", script);

        var records = ReferenceConverter("""
            public sealed record Row(int Value);
            public static class M
            {
                public static System.Type Run() => typeof(Row);
            }
            """);
        var error = await Assert.ThrowsAsync<OperationTransformationException>(records.Convert);
        Assert.Contains("does not expose a stable runtime type token", error.Message);
        Assert.AreEqual("typeof(Row)", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task RuntimeIndexer_ComputedReceiverAndMaterializedIndexAreEvaluatedOnce()
    {
        var converter = ReferenceConverter("""
            using System;

            public static class M
            {
                private static int trace;
                private static Buffer buffer;

                public sealed class Buffer
                {
                    public int stored;
                    public int Length { get { trace = trace * 10 + 3; return 6; } }
                    public int this[int index]
                    {
                        get { trace = trace * 10 + 4; return stored + index; }
                        set { trace = trace * 10 + 6; stored = value + index; }
                    }
                }

                private static Buffer GetBuffer() { trace = trace * 10 + 1; return buffer; }
                private static Index GetIndex() { trace = trace * 10 + 2; return ^2; }
                private static int Update() { trace = trace * 10 + 5; return 10; }

                public static bool Run()
                {
                    trace = 0;
                    buffer = new();
                    GetBuffer()[GetIndex()] += Update();
                    return trace == 123456 && buffer.stored == 18;
                }
            }
            """);

        var script = (await converter.Convert())!.ToKnRECMAScript();
        Assert.Contains("IndexModule.js", script);
        var run = script[script.IndexOf("export function Run()", StringComparison.Ordinal)..];
        var receiver = run.IndexOf("= GetBuffer()", StringComparison.Ordinal);
        var index = run.IndexOf("(GetIndex(), ", StringComparison.Ordinal);
        var length = run.IndexOf(".Length)", StringComparison.Ordinal);
        var getter = run.IndexOf(".$get_", StringComparison.Ordinal);
        var update = run.IndexOf(" + Update()", StringComparison.Ordinal);
        var setter = run.IndexOf(".$set_", StringComparison.Ordinal);
        Assert.IsTrue(receiver >= 0 && receiver < index && index < length && length < getter && getter < update && update < setter, run);
        Assert.HasCount(1, System.Text.RegularExpressions.Regex.Matches(run, @"GetBuffer\(\)"));
        Assert.HasCount(1, System.Text.RegularExpressions.Regex.Matches(run, @"GetIndex\(\)"));
    }
}
