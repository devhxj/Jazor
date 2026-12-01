using Acornima;
using Acornima.Ast;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class SourceTypeCompilationTests
{
    [TestMethod]
    public async Task Convert_AwaitMetadataOnlyCustomAwaitable_ReportsAwaitExpression()
    {
        const string librarySource = """
            using System;
            using System.Runtime.CompilerServices;

            public sealed class CustomAwaitable
            {
                public Awaiter GetAwaiter() => new();

                public sealed class Awaiter : INotifyCompletion
                {
                    public bool IsCompleted => true;
                    public int GetResult() => 7;
                    public void OnCompleted(Action continuation) => continuation();
                }
            }
            """;
        var library = CSharpCompilation.Create(
            "ExternalAwaitable", [CSharpSyntaxTree.ParseText(librarySource)],
            TestMetadataReferences.Net11, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var emission = library.Emit(image);
        Assert.IsTrue(emission.Success, string.Join(Environment.NewLine, emission.Diagnostics));
        var reference = MetadataReference.CreateFromImage(image.ToArray());

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert("""
            using System.Threading.Tasks;
            public static class TestModule
            {
                public static async Task<int> Run(CustomAwaitable value) => await value;
            }
            """, additionalReference: reference));

        Assert.AreEqual("await value", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
        StringAssert.Contains(error.Message, "Custom C# awaiters");
        StringAssert.Contains(error.Message, "Task<T>");
        StringAssert.Contains(error.Message, "host Promise");
    }

    [TestMethod]
    public async Task Convert_AwaitProjectedAndRuntimeAwaitables_UsesJavaScriptAwait()
    {
        var script = await Convert("""
            using ECMAScript;
            using System.Runtime.CompilerServices;
            using System.Threading.Tasks;

            [ECMAScript]
            public class HostPromise
            {
                public extern TaskAwaiter<int> GetAwaiter();
            }

            public static class TestModule
            {
                public static async Task<int> Run(
                    Task task, Task<int> result, ValueTask value, ValueTask<int> valueResult, HostPromise promise)
                {
                    await task;
                    await value;
                    await Task.Yield();
                    await task.ConfigureAwait(false);
                    await value.ConfigureAwait(false);
                    return await result.ConfigureAwait(false) + await valueResult + await promise;
                }
            }
            """);
        StringAssert.Contains(script, "await task;");
        StringAssert.Contains(script, "await value;");
        StringAssert.Contains(script, "await Promise.resolve();");
        StringAssert.Contains(script, "await Promise.resolve(task);");
        StringAssert.Contains(script, "await Promise.resolve(value);");
        StringAssert.Contains(script, "await Promise.resolve(result)");
        StringAssert.Contains(script, "await valueResult");
        StringAssert.Contains(script, "await promise");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Convert_HostQualificationStopsAtExplicitBoundary(bool useMetadata)
    {
        const string hostSource = """
            using ECMAScript;
            using System.ComponentModel;
            using HostBoundary = ECMAScript.BoundaryAttribute;

            namespace Other
            {
                public sealed class BoundaryAttribute : System.Attribute { }
                public sealed class ECMAScriptNameAttribute(string name) : System.Attribute { }
            }

            [ECMAScript, Description("@#")]
            public static class Outer
            {
                [ECMAScript, Other.Boundary, Other.ECMAScriptName("ignored"), ECMAScriptName(""), Description("@#ignored")]
                public static class Qualified
                {
                    public static extern int Read();
                }

                [ECMAScript, HostBoundary]
                public static class Globals
                {
                    [ECMAScript]
                    public static class Nested
                    {
                        public static extern int Read();
                    }
                }
            }
            """;
        const string callerSource = """
            public static class TestModule
            {
                public static int Run() => Outer.Qualified.Read() + Outer.Globals.Nested.Read();
            }
            """;
        MetadataReference? hostReference = null;
        if (useMetadata)
        {
            var hostTree = CSharpSyntaxTree.ParseText(hostSource, TestMetadataReferences.PreviewParseOptions);
            var hostCompilation = CSharpCompilation.Create(
                "HostQualification",
                [hostTree],
                TestMetadataReferences.Net11
                    .Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var assembly = new MemoryStream();
            var emission = hostCompilation.Emit(assembly);
            Assert.IsTrue(emission.Success, string.Join(Environment.NewLine, emission.Diagnostics));
            hostReference = MetadataReference.CreateFromImage(assembly.ToArray());
        }

        var script = await Convert(
            useMetadata ? callerSource : hostSource + Environment.NewLine + callerSource,
            additionalReference: hostReference);

        StringAssert.Contains(script, "Outer.Qualified.Read() + Nested.Read()");
        await AssertRun(script + """

            const Outer = { Qualified: { Read: () => 4 } };
            const Nested = { Read: () => 7 };
            """, 11);
    }

    [TestMethod]
    public async Task Convert_StringToStringUsesNativeMemberAndEvaluatesReceiverOnce()
    {
        var script = await Convert("""
            public static class TestModule
            {
                public static int Run()
                {
                    int calls = 0;
                    string Next()
                    {
                        calls++;
                        return "value";
                    }

                    var converted = Next().ToString();
                    return converted == "value" ? calls : -1;
                }
            }
            """);

        StringAssert.Contains(script, ".toString()");
        await AssertRun(script, 1);
    }

    [TestMethod]
    public async Task Convert_ImportedInlineCallPreservesFixedSlotInMethodGroup()
    {
        var script = await Convert("""
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScript("npm-example")]
                [ECMAScriptName("default")]
                [ECMAScriptInline("(\"default\")(__arg1, void 0, __arg2)")]
                public static extern int Sum(int first, int last);
            }

            public static class TestModule
            {
                public static int Run() => Host.Sum(4, 7);
                public static System.Func<int, int, int> Capture() => Host.Sum;
            }
            """);
        StringAssert.Contains(script, " from \"npm-example\";");
        StringAssert.Contains(script, "(4, void 0, 7)");
        StringAssert.Contains(script, "=>");
        Assert.AreEqual(2, script.Split("void 0").Length - 1);
    }

    [TestMethod]
    public async Task Convert_ImportedInlineExtensionMethodGroup_CapturesReceiverAndPreservesArgumentSlots()
    {
        var script = await Convert("""
            using ECMAScript;
            using System;

            [ECMAScript]
            public sealed class Host;

            [ECMAScript]
            public static class HostExtensions
            {
                [ECMAScript("./host.mjs")]
                [ECMAScriptName("default")]
                [ECMAScriptInline("(\"default\")(__arg1, void 0, __arg2)")]
                public static extern int Sum(this Host host, int last);
            }

            public static class TestModule
            {
                public static int Use(Host host, Host other)
                {
                    int calls = 0;
                    Host Evaluate()
                    {
                        calls++;
                        return host;
                    }

                    Func<int, int> captured = Evaluate().Sum;
                    Func<int, int> capturedLocal = host.Sum;
                    Func<Host, int, int> explicitReference = HostExtensions.Sum;
                    int created = calls;
                    Func<int, int> first = captured;
                    Func<int, int> second = captured;
                    for (int index = 0; index < 2; index++)
                    {
                        Func<int, int> current = Evaluate().Sum;
                        if (index == 0)
                            first = current;
                        else
                            second = current;
                        host = other;
                    }
                    host = other;
                    int result = captured(7) + captured(8) + capturedLocal(6) + explicitReference(other, 9)
                        + first(1) + second(1);
                    return created * 1000 + calls * 100 + result;
                }
            }
            """);

        await AssertRun(script + """

            export function Run() {
              const host = {value: 4};
              return Use(host, {value: 20});
            }
            """, 1388, ("host.mjs", """
            export default function (receiver, middle, last) {
              if (arguments.length !== 3 || middle !== undefined)
                throw new Error('incorrect forwarded arguments');
              return receiver.value + last;
            }
            """));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Convert_ExplicitMemberImports_ShareOneBindingAcrossUseOrder(bool inlineFirst)
    {
        var script = await Convert($$"""
            using ECMAScript;
            using System;

            [ECMAScript]
            public static class Host
            {
                [ECMAScript("npm-example")]
                [ECMAScriptName("model")]
                public static extern int Direct(int value);

                [ECMAScript("npm-example")]
                [ECMAScriptName("model")]
                [ECMAScriptInline("model(__arg1, void 0)")]
                public static extern int Inline(int value);

                [ECMAScript("npm-example")]
                [ECMAScriptName("model")]
                public static extern Func<int, int> Getter { get; }

                [ECMAScript("npm-example")]
                [ECMAScriptName("model")]
                public static extern int InlineGetter { [ECMAScriptInline("model(0, void 0)")] get; }
            }

            public static class TestModule
            {
                public static int Run() => {{(inlineFirst ? "Host.InlineGetter + Host.Inline(2) + Host.Direct(1)" : "Host.Direct(1) + Host.Inline(2) + Host.InlineGetter")}};
                public static Func<int, int> Capture() => Host.Direct;
                public static Func<int, int> CaptureInline() => Host.Inline;
                public static Func<int, int> Read() => Host.Getter;
            }
            """);

        var import = System.Text.RegularExpressions.Regex.Match(script, """import \{ model as (?<binding>\S+) \} from "npm-example";""");
        Assert.IsTrue(import.Success, script);
        Assert.AreEqual(1, script.Split(" from \"npm-example\";").Length - 1);
        var binding = import.Groups["binding"].Value;
        StringAssert.Contains(script, binding + "(1)");
        StringAssert.Contains(script, binding + "(2, void 0)");
        StringAssert.Contains(script, binding + "(0, void 0)");
        Assert.AreEqual(2, script.Split($"return {binding};").Length - 1);
        StringAssert.Contains(script, $"=> {binding}(");
    }

    [TestMethod]
    public async Task Convert_KeyedRefRejectsFieldsRequiringReadNormalization()
    {
        const string source = """
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg1")]
                public static extern Vue.VueComputedRef<TValue> Lens<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true, IndirectRead = true)] System.Func<T, TValue> key);

                [ECMAScriptInline("__arg1[__arg2] = __arg3")]
                public static extern void Set<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true)] System.Func<T, TValue> key, TValue value);
            }

            public static class TestModule
            {
                public sealed record Data(
                    double Regular,
                    [property: ECMAScriptRequiredRead] double Guarded,
                    [property: ECMAScriptOptional] double? Optional);

                public static double Run(Data source)
                {
                    Host.Set(source, value => value.Guarded, 0d);
                    return Host.Lens(source, value => value.Regular).Value;
                }
            }
            """;
        var script = await Convert(source);
        StringAssert.Contains(script, "Guarded");
        foreach (var (field, diagnostic) in new[] {
            ("Guarded", "Read 'Guarded' directly"),
            ("Optional", "Read optional property 'Optional' directly"),
        })
        {
            var invalid = source.Replace("public static double Run", "public static double? Run")
                .Replace("value => value.Regular", "value => value." + field);
            var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert(invalid));
            StringAssert.Contains(exception.Message, diagnostic);
        }
    }

    [TestMethod]
    [DataRow("row => row.Nested.Alias", "\"nested.wire\"")]
    [DataRow("row => row.Alias", "\"wire\"")]
    [DataRow("row => row.Nested.Fallback", "\"nested.Fallback\"")]
    [DataRow("row => row.Dot", "\"[first.last]\"")]
    [DataRow("row => row.Brackets", "\"item[text]\"")]
    [DataRow("row => row.Index", "cannot be represented")]
    [DataRow("row => row.Bracketed", "cannot be represented")]
    [DataRow("row => row.DotBracket", "cannot be represented")]
    [DataRow("row => row.DotClosingBracket", "cannot be represented")]
    [DataRow("row => row.DotNewline", "cannot be represented")]
    [DataRow("row => row.Nested.Dot", "segments must be nonempty")]
    [DataRow("row => row.Nested.Brackets", "segments must be nonempty")]
    [DataRow("row => row.Nested.ClosingBracket", "segments must be nonempty")]
    [DataRow("row => row.Items[0].Alias", "\"items[0].wire\"")]
    [DataRow("row => row.Items[First + 1].Leaves[2].Name", "\"items[1].leaves[2].Name\"")]
    [DataRow("row => row.Items[First + 1].Items[2].Alias", "array type already traversed")]
    [DataRow("row => row.Items[0].Items[1].Alias", "array type already traversed", true, false)]
    [DataRow("row => row.Branches[0].Next[1].Label", "array type already traversed", true, false)]
    [DataRow("row => row.Branches[0].Next[1]", "array type already traversed", true, false)]
    [DataRow("row => row.Branches[0].Next", "\"Branches[0].children\"", true, false)]
    [DataRow("row => row.DerivedBranches[0].Next[1].Label", "array type already traversed", true, false)]
    [DataRow("row => row.WritableBranches[0].Next[1].Label", "\"WritableBranches[0].children[1].Label\"", true, false)]
    [DataRow("row => row.Variants[0].Shorter[1].Label", "\"Variants[0].Shorter[1].Label\"", true, false)]
    [DataRow("row => row.Variants[0].Renamed[1].Label", "\"Variants[0].Renamed[1].Label\"", true, false)]
    [DataRow("row => row.Variants[0].Generic[1].Label", "\"Variants[0].Generic[1].Label\"", true, false)]
    [DataRow("row => row.GenericBranches[0].Variants[1].Label", "\"GenericBranches[0].Variants[1].Label\"", true, false)]
    [DataRow("row => row.Variants[0].Nullable[1].Label", "\"Variants[0].Nullable[1].Label\"", true, false)]
    [DataRow("row => row.ComputedBranches[0].Next[1].Label", "\"ComputedBranches[0].children[1].Label\"", true, false)]
    [DataRow("row => row.Items[0]", "\"items[0]\"")]
    [DataRow("row => row.Items[-1].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[uint.MaxValue].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[4294967294U].Alias", "\"items[4294967294].wire\"")]
    [DataRow("row => row.Items[4294967294L].Alias", "\"items[4294967294].wire\"")]
    [DataRow("row => row.Items[4294967294UL].Alias", "\"items[4294967294].wire\"")]
    [DataRow("row => row.Items[-1L].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[4294967295L].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[4294967295UL].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[other.Position].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[^1].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Grid[0, 0].Alias", "requires a nonnegative integral constant")]
    [DataRow("row => row.Items[0].Alias", "operation does not support indexed paths", false)]
    [DataRow("row => row.Nested.Alias", "\"nested.wire\"", false, false)]
    [DataRow("row => row[0].Alias", "requires a lambda")]
    [DataRow("row => row.Items[0].Dot", "segments must be nonempty")]
    [DataRow("row => row.Calculated", "requires a lambda")]
    [DataRow("row => other.Alias", "requires a lambda")]
    [DataRow("Selector", "requires a lambda")]
    [DataRow("row => { var selected = row.Alias; return selected; }", "requires a lambda")]
    public async Task Convert_FormFieldSelector_EncodesLiteralAndNestedPaths(
        string selector, string expected, bool arrayIndices = true, bool veeValidatePath = true)
    {
        var source = $$"""
            #nullable enable
            using System;
            using System.ComponentModel;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg2")]
                public static extern string Path<T, TValue>(
                    T source, [ECMAScriptPropertyPath(VeeValidatePath = {{(veeValidatePath ? "true" : "false")}},
                        ArrayIndices = {{(arrayIndices ? "true" : "false")}})] Func<T, TValue> key);
            }

            public static class TestModule
            {
                public sealed record Leaf(string Name);
                public sealed record Branch(
                    [property: Description("@#children")] Stem[] Next, string Label);
                public sealed record Stem(
                    [property: Description("@#children")] Branch[] Children, string Label);
                public sealed record ComputedBranch(
                    [property: Description("@#children")] ComputedStem[] Next, string Label);
                public sealed record ComputedStem(
                    [property: Description("@#children")] ComputedBranch[] Children, string Label)
                {
                    public string Computed => Label;
                }
                public record Labeled(string Label) : Vue.VueProps;
                public sealed record DerivedBranch(
                    string Label, [property: Description("@#children")] DerivedStem[] Next) : Labeled(Label);
                public sealed record DerivedStem(
                    string Label, [property: Description("@#children")] DerivedBranch[] Children) : Labeled(Label);
                public sealed record WritableBranch(string Label) : Vue.VueProps
                {
                    [Description("@#children")] public ReadOnlyStem[] Next { get; set; } = [];
                }
                public sealed record ReadOnlyStem(string Label) : Vue.VueProps
                {
                    [Description("@#children")] public WritableBranch[] Children { get; } = [];
                }
                public sealed record Variant(
                    string Label, Shorter[] Shorter, RenamedShape[] Renamed, Generic<double>[] Generic, Variant?[] Nullable);
                public sealed record Shorter(string Label);
                public sealed record RenamedShape(
                    string Label, Shorter[] Shorter, RenamedShape[] Renamed, Generic<double>[] Generic, Variant?[] Children);
                public sealed record Generic<T>(string Label, T Value);
                public sealed record GenericBranch<T>(Variant[] Variants);
                public sealed record Data(
                    [property: Description("@#nested")] Data Nested,
                    [property: Description("@#wire")] string Alias,
                    [property: Description("@#first.last")] string Dot,
                    [property: Description("@#item[text]")] string Brackets,
                    [property: Description("@#item[0]")] string Index,
                    [property: Description("@#[item]")] string Bracketed,
                    [property: Description("@#a.b[x")] string DotBracket,
                    [property: Description("@#a.b]")] string DotClosingBracket,
                    [property: Description("@#a.b\nc")] string DotNewline,
                    [property: Description("@#item]")] string ClosingBracket,
                    [property: Description("@#")] string Fallback,
                    [property: Description("@#items")] Data[] Items,
                    [property: Description("@#leaves")] Leaf[] Leaves,
                    Branch[] Branches,
                    ComputedBranch[] ComputedBranches,
                    DerivedBranch[] DerivedBranches,
                    WritableBranch[] WritableBranches,
                    Variant[] Variants,
                    GenericBranch<double>[] GenericBranches,
                    Data[,] Grid,
                    int Position)
                {
                    public string Calculated => Alias;
                    public Data this[int index] => Items[index];
                }

                private const int First = 0;
                private static string Selector(Data row) => row.Alias;
                public static string Run(Data row, Data other) => Host.Path(row, {{selector}});
            }
            """;
        if (expected.StartsWith('"'))
        {
            var script = await Convert(source);
            StringAssert.Contains(script, expected);
        }
        else
        {
            var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert(source));
            StringAssert.Contains(exception.Message, expected);
        }
    }

    [TestMethod]
    [DataRow("Plain", null)]
    [DataRow("WithVueProps", null)]
    [DataRow("WithCustomVueProps", "Value")]
    [DataRow("WithField", "Value.Number")]
    [DataRow("WithComputed", "Value.Number")]
    [DataRow("WithRef", "Value.Number")]
    [DataRow("WithOptional", null)]
    [DataRow("WithOptionalText", null)]
    [DataRow("WithInvalidOptional", "Value.Number")]
    [DataRow("WithRequired", "Value.Number")]
    [DataRow("WithProxyKey", "Value.Number")]
    [DataRow("WithProto", "Value.Number")]
    [DataRow("WithRaw", "Value.Number")]
    [DataRow("WithShallow", "Value.Number")]
    [DataRow("WithReactive", "Value.Number")]
    [DataRow("WithReadonly", "Value.Number")]
    [DataRow("WithSkip", "Value.Number")]
    [DataRow("WithNullableNested", null)]
    [DataRow("WithRef[]", "Value[].Number")]
    [DataRow("Plain[][]", null)]
    [DataRow("WithOptional[]", null)]
    [DataRow("WithShallowRef", "Value.Ref")]
    [DataRow("Vue.IVueRef<double>[]", null)]
    [DataRow("Vue.VueShallowRef<double>[]", null)]
    [DataRow("Vue.VueModelRef<double>[]", null)]
    [DataRow("Vue.VueProps[]", "Value[]")]
    [DataRow("Vue.VueReadonlyOptionalRef<double>[]", null)]
    [DataRow("Plain?", null)]
    [DataRow("Plain[]?", null)]
    [DataRow("Vue.VueShallowRef<WithRef>[][]", null)]
    [DataRow("RefLike[]", "Value[]")]
    [DataRow("Plain[,]", "Value")]
    [DataRow("Recursive", "Value.Next")]
    [DataRow("OpenRecord", "Value")]
    [DataRow("Generic<double>", "Value")]
    [DataRow("StructRecord", "Value")]
    [DataRow("Derived", "Value")]
    [DataRow("double", "Value")]
    public async Task Convert_PassiveModelSelector_RequiresPlainRecord(string payload, string? invalidMember)
    {
        var source = $$"""
            #nullable enable
            using System;
            using System.ComponentModel;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg2")]
                public static extern string Path<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true, RequirePlainRecord = true)] Func<T, TValue> key);
            }

            public static class TestModule
            {
                public sealed record Leaf(string Text, double Number, bool Enabled);
                public sealed record WithVueProps(Vue.IVueRef<double>[] Values) : Vue.VueProps;
                public record CustomVueProps : Vue.VueProps;
                public sealed record WithCustomVueProps(double Value) : CustomVueProps;
                public sealed record Plain(Leaf First, Leaf Second)
                {
                    public const string Kind = "plain";
                }
                public sealed record WithField { public double Number; }
                public sealed record WithComputed(double Initial) { public double Number => Initial; }
                public sealed record WithRef(Vue.IVueRef<double> Number);
                public sealed record WithShallowRef(Vue.VueShallowRef<WithRef> Ref);
                public sealed class RefLike { public double Value { get; set; } }
                public sealed record WithOptional([property: ECMAScriptOptional] double? Number);
                public sealed record WithOptionalText([property: ECMAScriptOptional] string? Text);
                public sealed record WithInvalidOptional([property: ECMAScriptOptional] double Number);
                public sealed record WithRequired([property: ECMAScriptRequiredRead] double Number);
                public sealed record WithProxyKey([property: Description("@#__v_isRef")] bool Number);
                public sealed record WithProto([property: Description("@#__proto__")] bool Number);
                public sealed record WithRaw([property: Description("@#__v_raw")] bool Number);
                public sealed record WithShallow([property: Description("@#__v_isShallow")] bool Number);
                public sealed record WithReactive([property: Description("@#__v_isReactive")] bool Number);
                public sealed record WithReadonly([property: Description("@#__v_isReadonly")] bool Number);
                public sealed record WithSkip([property: Description("@#__v_skip")] bool Number);
                public sealed record WithNullableNested(Leaf? Nested);
                public sealed record Recursive { public Recursive Next { get; init; } = default!; }
                public record OpenRecord;
                public sealed record Derived : OpenRecord;
                public sealed record Generic<T>(T Item);
                public readonly record struct StructRecord(double Item);
                public sealed record Data({{payload}} Value);

                public static string Run(Data row) => Host.Path(row, item => item.Value);
            }
            """;
        if (invalidMember is null)
        {
            var script = await Convert(source);
            StringAssert.Contains(script, "\"Value\"");
        }
        else
        {
            var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert(source));
            StringAssert.Contains(exception.Message, $"Passive Vue model property '{invalidMember}'");
        }
    }

    [TestMethod]
    [DataRow("Payload", "Root", null)]
    [DataRow("VuePayload", "Root", null)]
    [DataRow("DerivedVuePayload", "Root", "requires a non-null structural record")]
    [DataRow("Payload?", "Root", "requires a non-null structural record")]
    [DataRow("Reserved", "Root", "requires a non-null structural record")]
    [DataRow("WithField", "Root", "requires a non-null structural record")]
    [DataRow("WithComputed", "Root", "requires a non-null structural record")]
    [DataRow("DuplicateKeys", "Root", "requires a non-null structural record")]
    [DataRow("Empty", "Root", "requires a non-null structural record")]
    [DataRow("IVueRef<double>", "ToRef", null)]
    [DataRow("VueShallowRef<double>", "ToRef", "but the call expects")]
    [DataRow("IVueRef<double>", "ToRef", "Read 'Value' directly", "ECMAScriptRequiredRead")]
    [DataRow("IVueRef<double>?", "ToRef", "Read optional property 'Value' directly", "ECMAScriptOptional")]
    public async Task Convert_VueViewSelectors_ValidateRootAndRefType(
        string payload, string method, string? error, string? readAttribute = null)
    {
        var readAnnotation = readAttribute is null ? "" : $"[property: {readAttribute}] ";
        var source = $$"""
            #nullable enable
            using System;
            using System.ComponentModel;
            using ECMAScript;
            using static ECMAScript.Vue;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg2")]
                public static extern string Root<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true, RequireRecordView = true)] Func<T, TValue> key);
                [ECMAScriptInline("__arg2")]
                public static extern string ToRef<T>(
                    T source, [ECMAScriptPropertyPath(true, IndirectRead = true)] Func<T, IVueRef<double>> key);
            }

            public static class TestModule
            {
                public sealed record Payload(IVueRef<double> State);
                public sealed record VuePayload(IVueRef<double> State) : VueProps;
                public record IntermediateVuePayload : VueProps;
                public sealed record DerivedVuePayload(IVueRef<double> State) : IntermediateVuePayload;
                public sealed record Reserved([property: Description("@#__v_isRef")] bool Marker);
                public sealed record WithField { public double Value; }
                public sealed record WithComputed(double Initial) { public double Value => Initial; }
                public sealed record DuplicateKeys(double First, [property: Description("@#First")] double Second);
                public sealed record Empty;
                public sealed record Data([property: Description("@#payload")] {{readAnnotation}}{{payload}} Value);
                public static string Run(Data row) => Host.{{method}}(row, item => item.Value);
            }
            """;
        if (error is null)
            StringAssert.Contains(await Convert(source), "\"payload\"");
        else
            StringAssert.Contains((await Assert.ThrowsAsync<OperationTransformationException>(() => Convert(source))).Message, error);
    }

    [TestMethod]
    public async Task Convert_RecordViewSelector_WorksWithoutVueAssemblyReference()
    {
        var script = await Convert("""
            #nullable enable
            using ECMAScript;
            using System;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg2")]
                public static extern string Root<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true, RequireRecordView = true)] Func<T, TValue> key);
            }

            public static class TestModule
            {
                public sealed record Payload(double Count);
                public sealed record Data(Payload Value);
                public static string Run(Data row) => Host.Root(row, item => item.Value);
            }
            """, referenceVue: false);

        StringAssert.Contains(script, "\"Value\"");
    }

    [TestMethod]
    [DataRow("Host.Get(row, x => x.Child.Text)", "exactly one structural record data property")]
    [DataRow("Host.Get(row, x => x.Required)", "Read 'Required' directly")]
    [DataRow("Host.Get<Row, object>(row, x => x.Text)", "but the call expects")]
    [DataRow("Host.Set(row, x => x.Text, missing!)", null)]
    [DataRow("Host.Set<Row, string>(row, x => x.Text, missing)", "requires a non-null value")]
    [DataRow("Host.Set(row, x => x.Text, \"value\")", null)]
    [DataRow("Host.Set(row, x => x.Optional, missing)", null)]
    [DataRow("Host.Get(row, x => x.Optional)", null)]
    [DataRow("Host.Get(row, x => x.Text)", null)]
    [DataRow("Host.GetText(row, x => x.Text)", null)]
    [DataRow("Host.GetOther(row, x => x.Optional)", null)]
    [DataRow("Host.Get<Row, string>", "requires a direct call")]
    public async Task Convert_RecordKeySelector_PreservesSelectedTypeAndNullability(string call, string? error)
    {
        var source = $$"""
            #nullable enable
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg1[__arg2]")]
                public static extern TValue Get<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true, IndirectRead = false)] Func<T, TValue> key);

                [ECMAScriptInline("__arg2")]
                public static extern string GetText(TestModule.Row source,
                    [ECMAScriptPropertyPath(true)] Func<TestModule.Row, string> key);

                [ECMAScriptInline("__arg2")]
                public static extern string GetOther<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true)] Func<T, TValue> key);

                [ECMAScriptInline("__arg1[__arg2] = __arg3")]
                public static extern void Set<T, TValue>(
                    T source, [ECMAScriptPropertyPath(true)] Func<T, TValue> key, TValue value);
            }

            public static class TestModule
            {
                public sealed record Row(
                    string Text, Row Child,
                    [property: ECMAScriptOptional] string? Optional,
                    [property: ECMAScriptRequiredRead] string Required);

                public static void Run(Row row, string? missing)
                {
                    {{(call == "Host.Get<Row, string>" ? "Func<Row, Func<Row, string>, string> read = " : "")}}{{call}};
                }
            }
            """;
        if (error is null)
        {
            var script = await Convert(source);
            StringAssert.Contains(script, call.Contains("Optional") ? "Optional" : "Text");
            if (call == "Host.Get(row, x => x.Optional)")
                StringAssert.Contains(script, "?? null");
        }
        else
        {
            var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert(source));
            StringAssert.Contains(exception.Message, error);
        }
    }

    [TestMethod]
    [DataRow("Action<Row>", "row => { return; }")]
    [DataRow("Func<Row, Row, string>", "(left, right) => left.Text")]
    [DataRow("Func<string>", "() => \"key\"")]
    [DataRow("Func<Row, string>", "row => throw new Exception()")]
    public async Task Convert_RecordSelectorRejectsDelegatesWithoutOneFieldResult(string callback, string selector)
    {
        var source = $$"""
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg1")]
                public static extern string Path([ECMAScriptPropertyPath] {{callback}} key);
            }

            public sealed record Row(string Text);

            public static class TestModule
            {
                public static string Run() => Host.Path({{selector}});
            }
            """;
        var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert(source));
        StringAssert.Contains(exception.Message, "requires a lambda selecting structural record data properties");
    }

    [TestMethod]
    public async Task Convert_FixedBooleanArgumentsPreserveTrueAndFalse()
    {
        var script = await Convert("""
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg1 && !__arg2 ? __arg3 : -1")]
                [ECMAScriptFixedBooleanArgument(0, true)]
                [ECMAScriptFixedBooleanArgument(1, false)]
                public static extern int Select(int value);
            }

            public static class TestModule
            {
                public static int Run() => Host.Select(7);
            }
            """);
        await AssertRun(script, 7);
    }

    [TestMethod]
    public async Task Convert_FixedSlotKeepsAnOmittedOptionalArgumentAndAdaptsMethodGroup()
    {
        var script = await Convert("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public class Host
            {
                [ECMAScriptFixedBooleanArgument(2, false)]
                public extern int Select(int value, [System.Runtime.InteropServices.Optional] int? offset);
            }

            public static class TestModule
            {
                public static int Read(Host host)
                {
                    Func<int, int?, int> select = host.Select;
                    return host.Select(7) + select(8, 0);
                }
            }
            """);
        StringAssert.Contains(script, "host.Select(7, void 0, false)");
        StringAssert.Contains(script, "__jz_optionalCall(__jz_fixedArg0, __jz_fixedArg1, false)");
        StringAssert.Contains(script, "callback.bind(receiver)");
        StringAssert.Contains(script, ")(host, \"Select\")");

        await AssertRun(script + """

            export function Run() {
              const host = {
                Select(value, offset, fixed) {
                  if (this !== host || arguments.length !== 3 || fixed !== false)
                    throw new Error('invalid host call');
                  return value + (offset === undefined ? 10 : offset);
                }
              };
              return Read(host);
            }
            """, 25);
    }

    [TestMethod]
    public async Task Convert_FixedSlotsAndNamedArgumentsPreserveOrderAndOmission()
    {
        var script = await Convert("""
            using ECMAScript;
            using System.Runtime.InteropServices;

            [ECMAScript]
            public class Host
            {
                [ECMAScriptFixedBooleanArgument(5, false)]
                [ECMAScriptFixedBooleanArgument(1, true)]
                public extern int Select(int first, [Optional] int? middle, int last = 3,
                    int beforeFixed = 9, int trailing = 8);
            }

            public static class TestModule
            {
                private static int Next(ref int order, int digit)
                {
                    order = order * 10 + digit;
                    return digit;
                }

                public static int Read(Host host)
                {
                    int order = 0;
                    var omitted = host.Select(last: Next(ref order, 2), first: Next(ref order, 1));
                    var explicitNull = host.Select(1, null, 2);
                    return order * 100 + omitted * 10 + explicitNull;
                }
            }
            """);

        await AssertRun(script + """

            export function Run() {
              const host = {
                Select(first, flag, middle, last, beforeFixed, finalFlag) {
                  if (arguments.length !== 6 || first !== 1 || flag !== true || last !== 2 ||
                      beforeFixed !== 9 || finalFlag !== false)
                    throw new Error('invalid host call');
                  return middle === undefined ? 3 : middle === null ? 4 : -1;
                }
              };
              return Read(host);
            }
            """, 2134);
    }

    [TestMethod]
    public async Task Convert_HostAliasesKeepExplicitOptionalDefaults()
    {
        var script = await Convert("""
            using Runtime = ECMAScript.ECMAScriptAttribute;
            using Alias = ECMAScript.ECMAScriptNameAttribute;

            [Runtime]
            [Alias("widget")]
            public static class Host
            {
                [Alias("select")]
                public static extern int Select(int value = 12, int offset = 3);
            }

            public static class TestModule
            {
                private static int Local(int value = 6) => value;
                public static int Run() => Host.Select(offset: 9) + Local();
            }
            """);

        StringAssert.Contains(script, "widget.select(");
        StringAssert.Contains(script, "Local(6)");
        await AssertRun(script + """

            const widget = { select: (value, offset) => value * 100 + offset };
            """, 1215);
    }

    [TestMethod]
    public async Task Convert_SelectorConstructor_UsesBoundKeyWithoutAnInvocationResult()
    {
        var script = await Convert("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public class Host
            {
                public extern Host([ECMAScriptPropertyPath(true, IndirectRead = false)] Func<Data, double> key);
            }

            public sealed record Data(double Count);

            public static class TestModule
            {
                public static Host Run() => new(value => value.Count);
            }
            """);
        StringAssert.Contains(script, """new Host("Count")""");
    }

    [TestMethod]
    [DataRow("Text", "missing", false, "requires a non-null value")]
    [DataRow("Text", "missing!", false, null)]
    [DataRow("Required", "missing!", true, "Read 'Required' directly")]
    [DataRow("Optional", "missing", true, "Read optional property 'Optional' directly")]
    [DataRow("Optional", "missing", false, null)]
    public async Task Convert_SelectorConstructor_ValidatesPairedValuesAndIndirectReads(
        string property, string value, bool indirectRead, string? error)
    {
        var type = property == "Optional" ? "string?" : "string";
        var source = $$"""
            #nullable enable
            using System;
            using ECMAScript;

            [ECMAScript]
            public class Host<T>
            {
                public extern Host(
                    [ECMAScriptPropertyPath(true, IndirectRead = {{(indirectRead ? "true" : "false")}})] Func<Row, T> key,
                    T value);
            }

            public sealed record Row(string Text,
                [property: ECMAScriptRequiredRead] string Required,
                [property: ECMAScriptOptional] string? Optional);

            public static class TestModule
            {
                public static Host<{{type}}> Run(string? missing) =>
                    new Host<{{type}}>(row => row.{{property}}, {{value}});
            }
            """;
        if (error is null)
        {
            var script = await Convert(source);
            Assert.Contains($"\"{property}\", missing", script);
            return;
        }

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(source));
        Assert.Contains(error, failure.Message);
        Assert.Contains($"row => row.{property}", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_RequiredStructuralReadChecksUndefinedAndKeepsWritesRaw()
    {
        var script = await Convert("""
            using ECMAScript;
            using System.ComponentModel;

            public static class TestModule
            {
                public static double Run()
                {
                    var box = new Box<double> { Value = 0 };
                    var reads = 0;
                    Box<double> Next() { reads++; return box; }
                    var first = Next().Value++;
                    Next().Value += 2;
                    var second = Next().Value;
                    var writes = new Box<double>();
                    writes.Value = 4;
                    Box<double>? absent = null;
                    var inherited = new Inherited<string>();
                    try { _ = inherited.Value; return -2; }
                    catch (System.Exception) { }
                    var presentNull = new Box<string?> { Value = null };
                    return (box.HasValue && !new Box<double>().HasValue && (absent?.Value ?? -1) == -1 &&
                        presentNull.HasValue && presentNull.Value == null)
                        ? first + second + writes.Value + reads : -1;
                }
            }

            [ECMAScript]
            public sealed record Box<T>
            {
                [Description("@#wire.key"), ECMAScriptRequiredRead, ECMAScriptExplicitNull]
                public T Value { get; set; }
                public extern bool HasValue { [ECMAScriptInline("Object.hasOwn(__arg1, \"wire.key\")")] get; }
            }

            [ECMAScript]
            public sealed record Inherited<T>
            {
                [Description("@#toString"), ECMAScriptRequiredRead]
                public T Value { get; set; }
            }
            """);
        StringAssert.Contains(script, "Required property 'wire.key' is undefined.");
        await AssertRun(script, 10);
    }

    [TestMethod]
    public async Task Convert_FilteredSourceFieldInitializer_DeclaresHelperBeforeAllocation()
    {
        var script = await Convert("""
            public static class TestModule
            {
                private static readonly Model model = new(7);
                public static int Run() => model.Value;
            }
            internal sealed class Model
            {
                public Model(int value) { Value = value; }
                public int Value { get; }
            }
            """, new AstConverterOptions(AstConverterProfile.Standard, MemberFilter: _ => true));
        await AssertRun(script, 7);
    }

    [TestMethod]
    public async Task Convert_FilteredNamespacedSource_TraversesTheNamespaceBeforeFilteringMembers()
    {
        var script = await Convert("""
            namespace Demo;
            public static class TestModule { public static int Run() => Helpers.Read(); }
            internal static class Helpers { public static int Read() => 8; }
            """, new AstConverterOptions(AstConverterProfile.Standard, MemberFilter: _ => true), moduleName: "Demo.TestModule");
        await AssertRun(script, 8);
    }

    [TestMethod]
    public async Task Convert_HostConsumesMethodBody_SourceDependencyFilterStillDeclaresItsHelper()
    {
        var script = await Convert("""
            public static class TestModule
            {
                public static int Run() => 1;
                public static int Render() => Helpers.Read();
            }
            internal static class Helpers { public static int Read() => 5; }
            """, new AstConverterOptions(AstConverterProfile.Standard,
                MemberFilter: symbol => symbol.Name != "Render", SourceDependencyFilter: _ => true));
        StringAssert.Contains(script, "class Helpers", StringComparison.Ordinal);
        Assert.DoesNotContain("function Render", script, StringComparison.Ordinal);
        await AssertRun(script, 1);
    }

    [TestMethod]
    public async Task Convert_ConstructedGenericSourceProjection_KeepsOneModuleImplementation()
    {
        var script = await Convert("""
            public static class TestModule { public static int Run() => GenericHelper<int>.Read(); }
            public class GenericHelper<T> { public static int Read() => 4; }
            """, new AstConverterOptions(AstConverterProfile.Standard, ModulePolicy: new GenericProjectionPolicy()));
        Assert.DoesNotContain("class GenericHelper", script, StringComparison.Ordinal);
        await AssertRun(script, 4);
    }

    [TestMethod]
    public async Task Convert_FilteredRoot_StillIncludesTransitiveHelperDependencies()
    {
        var script = await Convert("""
            public static class TestModule
            {
                public static int Run() => Helpers.Read();
                public static bool Backend() => Server.Read();
            }
            internal static class Helpers { public static int Read() => new Derived().Value + new OtherDerived().Value; }
            internal class Base { public int Value = 3; }
            internal sealed class Derived : Base { }
            internal sealed class OtherDerived : Base { }
            internal static class Server { public static bool Read() => System.IO.File.Exists("server"); }
            """, new AstConverterOptions(AstConverterProfile.Standard, MemberFilter: symbol => symbol.Name != "Backend"));
        Assert.DoesNotContain("class Server", script, StringComparison.Ordinal);
        await AssertRun(script, 6);
    }

    [TestMethod]
    public async Task Convert_DeclaredNameOverrides_IncludeSourceHelpersWithoutLosingTheOverride()
    {
        var script = await Convert("""
            public static class TestModule { public static int Run() => new Model().Value; }
            internal sealed class Model { public int Value = 9; }
            """, createOptions: root => new AstConverterOptions(AstConverterProfile.Standard,
                DeclaredNames: new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default)
                {
                    [root.GetMembers("Run").Single()] = "ReadResult"
                }));
        StringAssert.Contains(script, "ReadResult", StringComparison.Ordinal);
        await AssertRun(script, 9);
    }

    [TestMethod]
    public void SourceDependencyAnalysis_InspectsConcreteTypeArgumentsWithoutRequiringRuntimeEmission()
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using System.Collections.Generic;
            public static class Root { public static int Run() => new List<Payload>().Count; }
            public sealed class Payload { public string Name { get; set; } = ""; }
            """, TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("SourceAnnotations", [tree], TestMetadataReferences.Net11);
        var root = compilation.GetTypeByMetadataName("Root")!;
        Assert.IsFalse(SourceTypeClosure.Collect(compilation, [root]).Any(static type => type.Name == "Payload"));
        Assert.IsTrue(SourceTypeClosure.Collect(compilation, [root], includeTypeAnnotations: true)
            .Any(static type => type.Name == "Payload"));
    }

    [TestMethod]
    public async Task Convert_UnrelatedModuleHelpers_KeepSeparateOwnership()
    {
        var script = await Convert("""
            using ECMAScript;
            [ECMAScriptModule("./first")]
            public static class TestModule { public static int Run() => First.Value(); }
            [ECMAScriptModule("./second")]
            public static class OtherModule { public static int Run() => Second.Value(); }
            internal static class First { public static int Value() => 3; }
            internal static class Second { public static int Value() => 9; }
            """);
        Assert.DoesNotContain("class Second", script, StringComparison.Ordinal);
        await AssertRun(script, 3);
    }

    [TestMethod]
    public async Task Convert_HostOwnedProtocolType_IsConsumedWithoutCopyingItsClrBody()
    {
        var script = await Convert("""
            public static class TestModule { public static int Run() => Protocol.Read(); }
            internal static class Protocol { public static int Read() => System.IO.File.Exists("server") ? 0 : 0; }
            """, new AstConverterOptions(AstConverterProfile.Standard,
                ModulePolicy: new ProtocolPolicy(), Host: new ProtocolHost()));
        Assert.DoesNotContain("class Protocol", script, StringComparison.Ordinal);
        await AssertRun(script, 5);
    }

    [TestMethod]
    public async Task Convert_SourceHelpersWithNameCollisions_KeepDistinctStableBindings()
    {
        var script = await Convert("""
            public static class TestModule
            {
                public static int Run() => new A.Model().Read() + new B.Model().Read();
            }
            namespace A { internal class Model { public int Read() => 2; } }
            namespace B { internal class Model { public int Read() => 5; } }
            """);
        await AssertRun(script, 7);
    }

    [TestMethod]
    public async Task Convert_SourceHelperBaseInRoot_EmitsBaseBeforeDerived()
    {
        var script = await Convert("""
            public static class TestModule
            {
                public class Base { public int Value = 3; }
                public static int Run() => new Derived().Value;
            }
            internal sealed class Derived : TestModule.Base { }
            """);
        await AssertRun(script, 3);
    }

    [TestMethod]
    public async Task Convert_NameofSourceType_DoesNotEmitRuntimeImplementation()
    {
        var script = await Convert("""
            public static class TestModule { public static string Run() => nameof(Backend.Read); }
            public class Backend { public bool Read() => System.IO.File.Exists("backend"); }
            """);
        Assert.DoesNotContain("class Backend", script, StringComparison.Ordinal);
        StringAssert.Contains(script, "\"Read\"", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_SharedSourceClass_RequiresOneModuleOwnerInsteadOfDuplicatingState()
    {
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => Convert("""
            using ECMAScript;
            [ECMAScriptModule("./first")]
            public static class TestModule { public static int Run() => Counter.Read(); }
            [ECMAScriptModule("./second")]
            public static class OtherModule { public static int Run() => Counter.Read(); }
            public static class Counter { private static int value; public static int Read() => ++value; }
            """));
        StringAssert.Contains(error.Message, "shared by generated modules", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_ErasedSourceTypeArgument_DoesNotMaterializeItsImplementation()
    {
        var script = await Convert("""
            using System.Collections.Generic;
            public static class TestModule { public static int Run() => new List<Backend>().Count; }
            public class Backend { public bool Read() => System.IO.File.Exists("backend"); }
            """);
        Assert.DoesNotContain("class Backend", script, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_UnmarkedSourceHelpers_EmitsAndExecutesTheirImplementations()
    {
        var script = await Convert("""
            public static class TestModule
            {
                public static int Run()
                {
                    var counter = new Counter(3);
                    counter.Increment();
                    ICounter view = counter;
                    return Helpers.Read(counter) + new Options(2).Value + view.Zero();
                }
            }
            internal sealed class Counter : CounterBase
            {
                public Counter(int value) : base(value) { }
                public void Increment() { Value++; }
            }
            internal interface ICounter { int Zero(); }
            internal class CounterBase : ICounter
            {
                public int Value;
                public CounterBase(int value) { Value = value; }
                public int Zero() => 0;
            }
            internal static class Helpers
            {
                public static int Read(Counter counter) => counter.Value;
            }
            internal sealed record Options(int Value);
            internal class Unrelated
            {
                public bool Read() => System.IO.File.Exists("server-only");
            }
            """);
        StringAssert.Contains(script, "extends CounterBase", StringComparison.Ordinal);
        Assert.DoesNotContain("Unrelated", script, StringComparison.Ordinal);
        Assert.DoesNotContain("class Options", script, StringComparison.Ordinal);
        await AssertRun(script, 6);
    }

    [TestMethod]
    public async Task Convert_ClassWithEmptyName_PreservesConstructorAndInstanceSemantics()
    {
        var script = await Convert("""
            public static class TestModule
            {
                [System.ComponentModel.Description("@#")]
                public sealed class Counter
                {
                    public int Value = 2;
                    public Counter(int value) { Value += value; }
                }
                public static int Run() => new Counter(5).Value;
            }
            """);
        StringAssert.Contains(script, "new Counter(5)", StringComparison.Ordinal);
        await AssertRun(script, 7);
    }

    [TestMethod]
    public async Task Convert_UnmarkedSourceHelper_StillRejectsUnmappedClrCalls()
    {
        var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert("""
            public static class TestModule
            {
                public static bool Run() => Helper.Read();
            }
            internal static class Helper
            {
                public static bool Read() => System.IO.File.Exists("missing");
            }
            """));
        StringAssert.Contains(exception.Message, "System.IO.File", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_SourceClosure_DoesNotCopyHostImplementations()
    {
        var script = await Convert("""
            using ECMAScript;
            [ECMAScript]
            public static class Browser
            {
                public static extern int Read();
            }
            public static class TestModule
            {
                public static int Run() => Browser.Read();
            }
            """);
        StringAssert.Contains(script, "Browser.Read()", StringComparison.Ordinal);
        Assert.DoesNotContain("class Browser", script, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_HostRecordOptionsKeepFixedBooleansAndExplicitNull()
    {
        var script = await Convert("""
            using ECMAScript;
            public record Options
            {
                [ECMAScriptFixedBoolean(true)]
                public bool Enabled => true;
                [ECMAScriptFixedBoolean(false)]
                public bool Disabled => false;
                [ECMAScriptExplicitNull]
                public string? Nullable { get; init; }
                public string? Omitted { get; init; }
            }
            public static class TestModule
            {
                public static Options Run() => new() { Nullable = null, Omitted = null };
            }
            """);

        StringAssert.Contains(script, "Enabled: true");
        StringAssert.Contains(script, "Disabled: false");
        StringAssert.Contains(script, "Nullable: null");
        Assert.DoesNotContain("Omitted", script, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_OptionalHostMembersNormalizeReadsAndPreserveAssignmentTargets()
    {
        var script = await Convert("""
            using ECMAScript;
            using System;
            using System.ComponentModel;
            [ECMAScript]
            public class Host
            {
                [ECMAScriptOptional]
                public extern int? Value { get; set; }
                [ECMAScriptOptional]
                [Description("@#")]
                public extern string? this[string key] { get; set; }
                [ECMAScriptOptional]
                public extern string? Read(string key);
                public extern string Call([System.Runtime.InteropServices.Optional] string? kind, string key = "");
                public extern string Ordered(string first, [System.Runtime.InteropServices.Optional] string? middle, string last = "", string trailing = "unused");
            }
            public static class TestModule
            {
                public static bool Run(Host host, string key)
                {
                    var missing = host.Value == null && host[key] == null && host.Read(key) == null;
                    Func<string, string?> read = host.Read;
                    host.Value = 2;
                    host.Value++;
                    host.Value = host.Value;
                    host[key] = "present";
                    return missing && read(key) == null && host.Call(key: key) == ""
                        && host.Ordered(last: key, first: "first") == "";
                }
            }
            """);

        StringAssert.Contains(script, """host["Value"] ?? null""");
        StringAssert.Contains(script, "host[key] ?? null");
        StringAssert.Contains(script, "host.Read(key) ?? null");
        StringAssert.Contains(script, "host.Value = 2");
        StringAssert.Contains(script, """host.Value = host["Value"] ?? null""");
        StringAssert.Contains(script, "host[key] = \"present\"");
        StringAssert.Contains(script, "void 0");
        StringAssert.Contains(script, "__jz_optionalArgs");
        Assert.DoesNotContain("unused", script, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task Convert_OptionalArguments_PreserveExplicitValuesAndClrDefaults()
    {
        var script = await Convert("""
            using ECMAScript;
            using System.Runtime.InteropServices;

            [ECMAScript]
            public class Host
            {
                public extern void Slots([Optional] int? first, [Optional] int? second);
                public extern void HostDefault(int first = 7, int second = 8);
            }

            public static class TestModule
            {
                private static int ClrDefault(int first = 7, int second = 8) => first + second;
                private static int ClrOptional([Optional] int first, int second = 8) => first + second;

                public static int Call(Host host, ECMAScript.Array<int> values)
                {
                    host.Slots();
                    host.Slots(second: 0);
                    host.Slots(null, 0);
                    host.HostDefault(second: 0);
                    values.Join();
                    return ClrDefault(second: 0) + ClrDefault() + ClrOptional(second: 2);
                }
            }
            """);

        StringAssert.Contains(script, "host.Slots()");
        StringAssert.Contains(script, "void 0");
        StringAssert.Contains(script, "host.Slots(null, 0)");
        StringAssert.Contains(script, "host.HostDefault((");
        StringAssert.Contains(script, "values.join()");
        StringAssert.Contains(script, "ClrDefault((");
        Assert.AreEqual(2, script.Split(" = 7, __arg$").Length - 1);
        StringAssert.Contains(script, "ClrDefault(7, 8)");

        await AssertRun(script + """

            export function Run() {
              const slots = [];
              const host = {
                Slots(...args) { slots.push(args); },
                HostDefault(first, second) {
                  if (first !== 7 || second !== 0) throw new Error('incorrect explicit default');
                }
              };
              const result = Call(host, []);
              if (slots.length !== 3 || slots[0].length !== 0 ||
                  slots[1].length !== 2 || slots[1][0] !== undefined || slots[1][1] !== 0 ||
                  slots[2].length !== 2 || slots[2][0] !== null || slots[2][1] !== 0)
                throw new Error('incorrect host argument slots');
              return result;
            }
            """, 24);
    }

    [TestMethod]
    public async Task Convert_OptionalCallbackAdaptsMissingValueInDirectCallsAndMethodGroups()
    {
        var script = await Convert("""
            using ECMAScript;
            using System;
            [ECMAScript]
            public class Store
            {
                [ECMAScriptOptional]
                public extern double? Update(string key, [ECMAScriptOptionalCallback] Func<double?, double?> write);
            }
            public static class TestModule
            {
                public static double? Direct(Store store, Func<Func<double?, double?>> supply) =>
                    store.Update(write: supply(), key: "key");
                public static Func<string, Func<double?, double?>, double?> Capture(Store store) => store.Update;
            }
            """);

        Assert.AreEqual(2, script.Split("$callback($value ?? null) ?? void 0").Length - 1, script);
        Assert.AreEqual(1, script.Split("supply()").Length - 1, script);
        StringAssert.Contains(script, "callback.bind(receiver)");
        StringAssert.Contains(script, ")(store, \"Update\")");

        await AssertRun(script + """

            export function Run() {
              let calls = 0;
              const store = {
                Update(key, write) {
                  if (this !== store || key !== 'key' || write() !== undefined)
                    throw new Error('invalid host call');
                  return undefined;
                }
              };
              const callback = value => {
                if (value !== null) throw new Error('missing callback value was not normalized');
                calls++;
                return null;
              };
              if (Direct(store, () => callback) !== null || Capture(store)('key', callback) !== null)
                throw new Error('missing result was not normalized');
              return calls;
            }
            """, 2);
    }

    [TestMethod]
    public async Task Convert_RestCallbackCapturesDelegateAndNormalizesArguments()
    {
        var script = await Convert("""
            using ECMAScript;
            using System;
            [ECMAScript]
            public class Host
            {
                [ECMAScriptName("register")]
                public extern int Register([ECMAScriptRestCallback] Func<string, UnknownValue?[], int> callback);
            }
            public static class TestModule
            {
                public static int Direct(Host host, Func<Func<string, UnknownValue?[], int>> supply) =>
                    host.Register(supply());
                public static Func<Func<string, UnknownValue?[], int>, int> Capture(Host host) => host.Register;
            }
            """);

        Assert.AreEqual(2, script.Split("...$args").Length - 1, script);
        Assert.AreEqual(2, script.Split("$args.map(").Length - 1, script);
        Assert.AreEqual(1, script.Split("supply()").Length - 1, script);
        StringAssert.Contains(script, "callback.bind(receiver)");
        StringAssert.Contains(script, ")(host, \"register\")");

        await AssertRun(script + """

            export function Run() {
              let supplyCalls = 0;
              const marker = {};
              const host = {
                register(callback) {
                  if (this !== host) throw new Error('lost host receiver');
                  return callback('empty') + callback('many', undefined, null, 0, false, marker);
                }
              };
              const callback = (name, args) => {
                if (name === 'empty' && args.length === 0) return 1;
                if (name === 'many' && args.length === 5 && args[0] === null && args[1] === null &&
                    args[2] === 0 && args[3] === false && args[4] === marker) return 2;
                throw new Error('unexpected callback arguments');
              };
              const direct = Direct(host, () => { supplyCalls++; return callback; });
              const forwarded = Capture(host)(callback);
              return direct + forwarded + supplyCalls;
            }
            """, 7);
    }

    [TestMethod]
    public async Task Convert_OptionalImportedPropertyNormalizesUndefined()
    {
        var script = await Convert("""
            using ECMAScript;
            [ECMAScript("host-values")]
            public static class Host
            {
                [ECMAScriptName("optionalValue")]
                [ECMAScriptOptional]
                public static extern string? Value { get; }
            }
            public static class TestModule
            {
                public static bool Run() => Host.Value == null;
            }
            """);

        StringAssert.Contains(script, "optionalValue");
        StringAssert.Contains(script, "?? null");
    }

    [TestMethod]
    public async Task Convert_HostArgumentRewriteStillWritesBackRefResult()
    {
        var script = await Convert("""
            using ECMAScript;
            [ECMAScript]
            public static class Host
            {
                public static extern bool TryRead(ref int value);
            }
            public static class TestModule
            {
                public static int Run()
                {
                    var value = 1;
                    Host.TryRead(ref value);
                    return value;
                }
            }
            """, new AstConverterOptions(AstConverterProfile.Standard, Host: new RefArgumentHost()));

        StringAssert.Contains(script, "Host.TryRead(value)");
        StringAssert.Contains(script, "[1]");
        StringAssert.Contains(script, "return value");
    }

    [TestMethod]
    public async Task Convert_NamedHostRefAndOutArgumentsKeepWritebackOrder()
    {
        var script = await Convert("""
            using ECMAScript;
            [ECMAScript]
            public static class Host
            {
                public static extern void Exchange(out int first, ref int second);
            }
            public static class TestModule
            {
                public static int Run()
                {
                    var second = 7;
                    Host.Exchange(second: ref second, first: out var first);
                    return first * 10 + second;
                }
            }
            """);

        StringAssert.Contains(script, "Host.Exchange(");
        StringAssert.Contains(script, "first = ");
        StringAssert.Contains(script, "second = ");
        StringAssert.Contains(script, "[0]");
        StringAssert.Contains(script, "[1]");
    }

    [TestMethod]
    public async Task Convert_InlineDeconstructUsesHostTupleWithoutCallingAMethod()
    {
        var script = await Convert("""
            using ECMAScript;
            [ECMAScript]
            public sealed class HostTuple
            {
                [ECMAScriptInline("__arg1")]
                public extern void Deconstruct(out int first, out int second);
            }
            public static class TestModule
            {
                public static int Run(HostTuple tuple)
                {
                    var (first, second) = tuple;
                    return first + second;
                }
            }
            """);

        Assert.DoesNotContain(".Deconstruct(", script, StringComparison.Ordinal);
        StringAssert.Contains(script, "[0]");
        StringAssert.Contains(script, "[1]");
    }

    [TestMethod]
    public async Task Convert_PartialRecordReadsSingleAndNestedPaths()
    {
        var script = await Convert("""
            using ECMAScript;
            using System;
            public record Detail([property: ECMAScriptName("item-count")] int Count);
            public record Shape(string Name, int? Score, Detail? Child) : Vue.VueProps;
            public static class TestModule
            {
                public static bool Run(Func<Vue.PartialRecord<Shape>> snapshot) =>
                    snapshot().Get(value => value.Name) == null &&
                    snapshot().GetValue(value => value.Score) == null &&
                    snapshot().GetValue(value => value.Child!.Count) == null;
            }
            """);

        StringAssert.Contains(script, """snapshot()["Name"] ?? null""");
        StringAssert.Contains(script, """snapshot()["Score"] ?? null""");
        StringAssert.Contains(script, """snapshot()["Child"]?.["item-count"] ?? null""");
    }

    [TestMethod]
    [DataRow("snapshot.GetValue(selector)", "selecting a record data property path")]
    [DataRow("snapshot.GetValue(value => 1)", "selecting a record data property path")]
    [DataRow("snapshot.GetValue(value => { var count = value.Score; return count; })", "selecting a record data property path")]
    [DataRow("snapshot.GetValue<long>(value => value.Score)", "selecting a record data property path")]
    [DataRow("snapshot.GetValue(value => value.Computed)", "selecting a record data property path")]
    [DataRow("snapshot.GetValue(value => other.Score)", "selecting a record data property path")]
    [DataRow("((Func<Func<Shape, int>, int?>)snapshot.GetValue<int>)(selector)", "direct call with a property selector")]
    public async Task Convert_PartialRecordRejectsSelectorsOutsideRecordPropertyContract(string expression, string message)
    {
        var exception = await Assert.ThrowsAsync<OperationTransformationException>(() => Convert($$"""
            using ECMAScript;
            using System;
            public record Shape(int Score) : Vue.VueProps
            {
                public int Computed => Score + 1;
            }
            public static class TestModule
            {
                public static bool Run(Vue.PartialRecord<Shape> snapshot, Shape other, Func<Shape, int> selector)
                    => {{expression}} == null;
            }
            """));
        StringAssert.Contains(exception.Message, message);
    }

    private static async Task<string> Convert(string source, AstConverterOptions? options = null,
        Func<INamedTypeSymbol, AstConverterOptions>? createOptions = null, string moduleName = "TestModule",
        bool referenceVue = true, MetadataReference? additionalReference = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, "source-types.cs");
        var references = TestMetadataReferences.Net11
            .Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location));
        if (referenceVue)
            references = references.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.Vue).Assembly.Location));
        if (additionalReference is not null)
            references = references.Add(additionalReference);
        var compilation = CSharpCompilation.Create("SourceTypes_" + Guid.NewGuid().ToString("N"), [tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        options = createOptions?.Invoke(compilation.GetTypeByMetadataName(moduleName)!) ?? options;
        var converter = new AstConverter(compilation.GetTypeByMetadataName(moduleName)!, compilation.GetSemanticModel(tree), options);
        var first = (await converter.Convert())!.ToKnRECMAScript();
        var second = (await new AstConverter(compilation.GetTypeByMetadataName(moduleName)!, compilation.GetSemanticModel(tree), options).Convert())!.ToKnRECMAScript();
        Assert.AreEqual(first, second);
        _ = new Parser().ParseModule(first);
        return first;
    }

    private static async Task AssertRun(string script, int expected, (string Name, string Content)? importedModule = null)
    {
        var root = Path.Combine(RepositoryTemp.Root, "source-types-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
            if (importedModule is { } module)
                await File.WriteAllTextAsync(Path.Combine(root, module.Name), module.Content);
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import { Run } from './app.mjs';
                globalThis.__jazorTest('source type semantics', () => {
                  const actual = Run();
                  if (actual !== {{expected}}) throw new Error(`unexpected result: ${actual}`);
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RefArgumentHost : SemanticWalkerHost
    {
        public override Expression? RewriteInvocationArgumentPreorder(
            IInvocationOperation operation, IArgumentOperation argumentOperation, int argumentIndex, SenseArgument argument)
            => operation.TargetMethod.Name == "TryRead" ? new Identifier("value") : null;
    }

    private sealed class ProtocolPolicy : AstConverterModulePolicy
    {
        public override bool ShouldIncludeSourceDependency(INamedTypeSymbol type) => type.Name != "Protocol";
    }

    private sealed class GenericProjectionPolicy : AstConverterModulePolicy
    {
        public override IEnumerable<INamedTypeSymbol> EnumerateModuleTypes(INamedTypeSymbol moduleType)
        {
            yield return moduleType;
            var helper = moduleType.ContainingNamespace.GetTypeMembers("GenericHelper").Single();
            yield return helper.Construct(helper.BaseType!);
        }
    }

    private sealed class ProtocolHost : SemanticWalkerHost
    {
        public override Expression? RewriteInvocationPreorder(IInvocationOperation operation, SenseArgument argument)
            => operation.TargetMethod.ContainingType.Name == "Protocol" ? new NumericLiteral(5, "5") : null;
    }
}
