using Jazor.Npm;
using Jazor.Common.SourceMaps;
using System.Text.Json;
using Jolt.Compiler;
using Jolt.Npm;

namespace Jolt.Compiler.Test;

[TestClass]
public sealed class ProjectCompilerTests
{
    [TestMethod]
    public async Task Compile_RepeatedElementSignaturesRetainEachTagAndBreakpointLocation()
    {
        const string source = "<header title=\"first\">A</header>\n<footer title=\"last\">B</footer>";
        var result = await JoltProjectCompiler.CompileAsync([new("Layout.jazor", source)]);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        var module = result.Modules.Single();
        var lines = module.Content.Split('\n');
        var map = new SourceMapReader().Read(module.SourceMap);
        foreach (var (tag, title, sourceLine) in new[] { ("header", "first", 0), ("footer", "last", 1) })
        {
            var call = $"$joltH(\"{tag}\", {{ \"title\": \"{title}\" }}";
            var line = Array.FindIndex(lines, text => text.Contains(call, StringComparison.Ordinal));
            Assert.IsTrue(line >= 0, module.Content);
            Assert.IsTrue(map.Segments.Any(segment => segment.GeneratedLine == line && segment.SourceLine == sourceLine &&
                segment.SourceColumn == 1 && map.Sources[segment.SourceIndex].Path == "Layout.jazor"), $"No source mapping for <{tag}>");
        }
    }

    [TestMethod]
    [DataRow("Page.jazor", "./clr/")]
    [DataRow("Pages/Nested/Page.jazor", "../../clr/")]
    public async Task Compile_ImportsClrFromTheSharedOutputRoot(string path, string relativeClr)
    {
        const string source = """
            <p>@Matches</p>
            @code {
                [Parameter] public string Text { get; set; } = "";
                private bool Matches => Text.StartsWith("page", StringComparison.OrdinalIgnoreCase);
            }
            """;
        var result = await JoltProjectCompiler.CompileAsync([new(path, source)]);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        var module = result.Modules.Single();
        CollectionAssert.Contains(module.ClrImports.ToArray(), "clr/System/StringModule.js");
        StringAssert.Contains(module.Content, $"from \"{relativeClr}System/StringModule.js\"");
    }

    [TestMethod]
    public async Task Compile_BindsGenericArrayCallbackAndSlotToTheSameType()
    {
        const string list = """
            @typeparam T
            <div>
                @foreach (var item in Items) {
                    <slot name="item" value="@item" />
                    <button @onclick="() => Choose(item)">Select</button>
                }
            </div>
            @code {
                [Parameter, EditorRequired] public T[] Items { get; set; } = [];
                [Parameter, EditorRequired] public Action<T> Choose { get; set; } = default!;
            }
            """;
        const string app = """
            <TypedList Items="@Items" Choose="@Pick">
                <template #item context="row"><p>@row.value.Length</p></template>
            </TypedList>
            @code { private string[] Items = ["one"]; private void Pick(string item) { } }
            """;
        var namedChild = app.Replace("<template #item context=", "<Item Context=").Replace("</template>", "</Item>");
        foreach (var source in new[] { app, app.Replace("<TypedList ", "<TypedList T=\"string\" "), namedChild })
        {
            var result = await JoltProjectCompiler.CompileAsync([new("App.jazor", source), new("TypedList.jazor", list)]);
            Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
            StringAssert.Contains(result.Modules[0].Content, "row[\"value\"].length");
            StringAssert.Contains(result.Modules[1].Content, "new __StateTypedList");
            Assert.IsFalse(result.Modules[0].Content.Contains("__JoltBindType", StringComparison.Ordinal));
        }
        foreach (var (source, expected) in new[]
        {
            (app.Replace("Pick(string", "Pick(bool"), "CS1503"),
            (app.Replace("value.Length", "value.Missing"), "CS1061"),
            (app.Replace("Items=\"@Items\"", "Items=\"42\""), "JOLT1021"),
            (app.Replace("<TypedList ", "<TypedList T=\"bool\" "), "CS1503"),
        })
        {
            var result = await JoltProjectCompiler.CompileAsync([new("App.jazor", source), new("TypedList.jazor", list)]);
            Assert.IsEmpty(result.Modules);
            Assert.IsTrue(result.Diagnostics.Any(diagnostic => diagnostic.Id == expected && diagnostic.Location.SourceSpan.Length > 0),
                string.Join(Environment.NewLine, result.Diagnostics));
        }
    }

    [TestMethod]
    public async Task Compile_SingleChildSlotIgnoresIndentationAndRetainsAuthoredSpacing()
    {
        async Task<string> RenderModule(string content)
        {
            var result = await JoltProjectCompiler.CompileAsync([
                new("App.jazor", $"<Panel><template #reference>{content}</template></Panel>"),
                new("Panel.jazor", "<div><slot name=\"reference\" /></div>"),
            ]);
            Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
            return result.Modules[0].Content;
        }

        var compact = await RenderModule("<button>Open</button>");
        StringAssert.Contains(compact, "\"button\"");
        Assert.AreEqual(compact, await RenderModule("\n    <button>Open</button>\n"));
        Assert.AreNotEqual(compact, await RenderModule("&nbsp;<button>Open</button>"));
        Assert.AreNotEqual(await RenderModule("<i /><b />"), await RenderModule("<i /> <b />"));
    }

    [TestMethod]
    public async Task Compile_ResolvesDefaultAndExplicitNamedChildrenAndReportsAmbiguity()
    {
        const string panel = """<section><slot name="header" /><slot /></section>""";
        const string source = """<Panel><Header><h1>Header</h1></Header><ChildContent><p>Body</p></ChildContent></Panel>""";
        var inputs = new[] { new JoltSource("App.jazor", source), new JoltSource("Panel.jazor", panel) };
        var result = await JoltProjectCompiler.CompileAsync(inputs);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        StringAssert.Contains(result.Modules[0].Content, "h1");
        StringAssert.Contains(result.Modules[0].Content, "Body");

        result = await JoltProjectCompiler.CompileAsync([.. inputs, new("Header.jazor", "<strong>Component</strong>")]);
        var diagnostic = result.Diagnostics.Single();
        StringAssert.Contains(diagnostic.GetMessage(), "both a child component and a slot");
        Assert.AreEqual("Header", source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
    }

    [TestMethod]
    public async Task Compile_MixedStyleBlocksKeepSourceOrderAndNestedStyles()
    {
        var result = await JoltProjectCompiler.CompileAsync([new("Panel.jazor", """
            <style>.first { content: "@@media"; } /* @@media */</style>
            <div><style>.nested { color: green }</style></div>
            <style scoped>@media (width > 1px) { .middle { color: blue } }</style>
            <style>@@media (width > 2px) { .last { color: black } }</style>
            """)]);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        var module = result.Modules.Single();
        const string header = "/* jolt-style-blocks */\n";
        using var blocks = System.Text.Json.JsonDocument.Parse(module.ScopedCss![header.Length..]);
        var styles = blocks.RootElement.EnumerateArray().ToArray();
        Assert.HasCount(3, styles);
        StringAssert.Contains(styles[0].GetProperty("css").GetString()!, "content: \"@@media\"; } /* @@media */");
        Assert.AreEqual(System.Text.Json.JsonValueKind.Null, styles[0].GetProperty("scope").ValueKind);
        StringAssert.Contains(styles[1].GetProperty("scope").GetString()!, "data-v-");
        StringAssert.Contains(styles[1].GetProperty("css").GetString()!, "@media (width > 1px)");
        StringAssert.Contains(styles[2].GetProperty("css").GetString()!, "@media (width > 2px)");
        StringAssert.Contains(module.Content, ".nested");
        Assert.IsFalse(module.Content.Contains(".first", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Compile_ScopedCssUsesAStablePerModuleIdAndSideEffectImport()
    {
        const string source = "<p class=\"label\">Text</p>\n<style scoped>\n@media (width > 4px) { .label { color: red; } }\n</style>";
        var result = await JoltProjectCompiler.CompileAsync([new("Panel.jazor", source), new("Other/Panel.jazor", source)]);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        foreach (var module in result.Modules)
        {
            var css = module.ScopedCss!;
            var scope = css.Split(' ')[1];
            StringAssert.Contains(module.Content, $"\"__scopeId\": \"{scope}\"");
            StringAssert.Contains(module.Content, "import \"./Panel.jolt.css\";");
            StringAssert.Contains(css, "@media (width > 4px)");
            Assert.IsFalse(module.Content.Contains("$joltH(\"style\"", StringComparison.Ordinal));
        }
        Assert.AreNotEqual(result.Modules[0].ScopedCss, result.Modules[1].ScopedCss);
    }

    [TestMethod]
    public async Task Compile_ExportsStaticMembersAndKeepsComponentStatePrivate()
    {
        var result = await JoltProjectCompiler.CompileAsync([new("Counter.jazor", """
            <button @onclick="@Increment">@Count</button>
            @code {
                public static int Step = 2;
                private int Count;
                private static int Double(int value) => value * 2;
                public const int Initial = 3;
                private void Increment() => Count = Advance(Count);
                public static int Advance(int value) => Double(value) + Step + Initial;
            }
            """)]);
        Assert.AreEqual(0, result.Diagnostics.Count, string.Join(Environment.NewLine, result.Diagnostics));
        var module = result.Modules.Single().Content;
        StringAssert.Contains(module, "export let Step = 2");
        StringAssert.Contains(module, "export const Initial = 3");
        StringAssert.Contains(module, "export function Advance(");
        StringAssert.Contains(module, "function Double(");
        Assert.IsFalse(module.Contains("export function Double", StringComparison.Ordinal));
        Assert.IsFalse(module.Contains("export class __StateCounter", StringComparison.Ordinal));
        StringAssert.Contains(module, "export default");
        StringAssert.Contains(module, "$joltReactive(new __StateCounter");
        StringAssert.Contains(module, "Advance(");
    }

    [TestMethod]
    public async Task Compile_ErasesHostInterfaceSharedByStaticExportAndInstance()
    {
        var result = await JoltProjectCompiler.CompileAsync([new("Worker.jazor", """
            @code {
                [ECMAScript.ECMAScript]
                public interface IWorker {
                    [ECMAScript.ECMAScriptName("read")]
                    string Read();
                }
                public static string Read(IWorker worker) => worker.Read();
                private string ReadAgain(IWorker worker) => Read(worker);
            }
            """)]);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        var js = result.Modules.Single().Content;
        StringAssert.Contains(js, "export function Read(");
        StringAssert.Contains(js, "worker.read()");
        Assert.DoesNotContain("class IWorker", js);
    }

    [TestMethod]
    public async Task Compile_UnnamedElement_ReportsDiagnosticDuringEditing()
    {
        var result = await JoltProjectCompiler.CompileAsync([new("App.jazor", "<\n@code { private int Count = 1; }")]);
        Assert.IsTrue(result.Diagnostics.Any(diagnostic => diagnostic.Id == "JOLT1017"));
        Assert.IsEmpty(result.Modules);
    }

    [TestMethod]
    public async Task Compile_LongProp_PreservesExactIntegerBeyondDoublePrecision()
    {
        var result = await JoltProjectCompiler.CompileAsync([
            new("App.jazor", """<Counter Count="9007199254740993" />"""),
            new("Counter.jazor", "@code { [Parameter] public long Count { get; set; } }"),
        ]);
        Assert.AreEqual(0, result.Diagnostics.Count, string.Join(Environment.NewLine, result.Diagnostics));
        StringAssert.Contains(result.Modules.Single(m => m.Name == "App").Content, "9007199254740993n");
    }

    [TestMethod]
    public async Task Compile_RendersReactivityAndLocalComponentBindings()
    {
        var result = await JoltProjectCompiler.CompileAsync([
            new("App.jazor", """
                <main>
                    <p>@Count</p>
                    @if (Count > 0) { <i>positive</i> }
                    @foreach (var number in new int[] { 2, 3 }) { <span>@number</span> }
                    <Counter Count="@Count" OnChange="@Update">
                        <template #header><b>Header</b></template>
                        Increase
                    </Counter>
                </main>
                @code {
                    private int Count;
                    private void Update(int value) => Count = value;
                }
                """),
            new("Counter.jazor", """
                <button @onclick="@Click"><slot name="header" /><slot /></button>
                @code {
                    [Parameter, EditorRequired] public int Count { get; set; }
                    [Parameter] public Action<int>? OnChange { get; set; }
                    private void Click() => OnChange?.Invoke(Count + 1);
                }
                """),
        ]);

        Assert.AreEqual(0, result.Diagnostics.Count, string.Join(Environment.NewLine, result.Diagnostics));
        var parent = result.Modules.Single(module => module.Name == "App");
        var child = result.Modules.Single(module => module.Name == "Counter");
        StringAssert.Contains(parent.Content, "from \"./Counter.mjs\"");
        StringAssert.Contains(parent.Content, "if (");
        StringAssert.Contains(parent.Content, "for (");
        StringAssert.Contains(parent.Content, "\"header\"");
        StringAssert.Contains(child.Content, "$joltReactive(new __StateCounter");
        StringAssert.Contains(child.Content, "\"onClick\"");
        StringAssert.Contains(child.Content, "\"$joltProps\"");
        using var sourceMap = JsonDocument.Parse(parent.SourceMap);
        Assert.AreEqual("App.jazor", sourceMap.RootElement.GetProperty("sources")[0].GetString());
        Assert.IsFalse(string.IsNullOrEmpty(sourceMap.RootElement.GetProperty("mappings").GetString()));
    }

    [TestMethod]
    public async Task Compile_UsesRoslynInferredLocalSlotPayloadAndEventSignatures()
    {
        var result = await JoltProjectCompiler.CompileAsync([
            new("App.jazor", """
                <Child OnChange="@Update">
                    <template #header context="scope"><span>@(scope.value + 1)</span></template>
                </Child>
                @code { private void Update(int count) { } }
                """),
            new("Child.jazor", """
                @foreach (var number in new[] { 2, 3 }) { <slot name="header" value="@number" /> }
                @code { [Parameter] public Action<int>? OnChange { get; set; } }
                """),
        ]);

        Assert.AreEqual(0, result.Diagnostics.Count, string.Join(Environment.NewLine, result.Diagnostics));
        StringAssert.Contains(result.Modules[0].Content, "scope[\"value\"] + 1");
        StringAssert.Contains(result.Modules[1].Content, "\"value\": number");
    }

    [TestMethod]
    public async Task Compile_ComponentEventMayIgnorePayloadOrSelectTypedOverload()
    {
        var definition = new NpmDefinition("widget.d.ts", 0, 1);
        var changed = new NpmVueEvent([[new("page", "number")]], definition);
        var widget = new NpmVueComponent("widgets", "Meter", "widgets", "1.0.0", "index.mjs", "widget.d.ts",
            definition, new Dictionary<string, NpmVueProp>(),
            new Dictionary<string, NpmVueEvent> { ["changed"] = changed }, new Dictionary<string, NpmVueSlot>());
        const string page = """
            @using Npm.Widgets
            <Meter @onchanged="Refresh" /><Meter @onchanged="Select" /><Meter @onchanged="@(() => Refresh())" />
            @code {
                [Parameter] public Action Refresh { get; set; } = default!;
                private void Select() { }
                [ECMAScript.ECMAScriptName("selectPage")] private void Select(double page) { }
            }
            """;
        var options = new JoltCompileOptions(NpmComponents: [widget]);
        var result = await JoltProjectCompiler.CompileAsync([new("Page.jazor", page)], options);
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        StringAssert.Contains(result.Modules.Single().Content, "\"onChanged\"");
        var script = result.Modules.Single().Content;
        StringAssert.Contains(script, "})(this, \"selectPage\")");
        StringAssert.Contains(script, "const bound = callback.bind(receiver);");
        StringAssert.Contains(script, "bound.$jazorEventEntries = [[callback, receiver]];");
        var invalid = await JoltProjectCompiler.CompileAsync(
            [new("Page.jazor", page.Replace("Action Refresh", "Action<string> Refresh"))], options);
        Assert.IsTrue(invalid.Diagnostics.Count > 0);
        Assert.IsEmpty(invalid.Modules);
    }

    [TestMethod]
    public async Task Compile_ComponentEventNamesMatchVueListenerProps()
    {
        var definition = new NpmDefinition("widget.d.ts", 0, 1);
        var eventType = new NpmVueEvent([[new("value", "number")]], definition);
        var widget = new NpmVueComponent("widgets", "Meter", "widgets", "1.0.0", "index.mjs", "widget.d.ts",
            definition, new Dictionary<string, NpmVueProp>(),
            new Dictionary<string, NpmVueEvent> { ["level-change"] = eventType, ["update:step-size"] = eventType },
            new Dictionary<string, NpmVueSlot>());
        var result = await JoltProjectCompiler.CompileAsync([new("Page.jazor", """
            @using Npm.Widgets
            <Meter @onlevel-change="Update" @onupdate:step-size="Update" />
            @code { private void Update(double value) { } }
            """)], new JoltCompileOptions(NpmComponents: [widget]));
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        var module = result.Modules.Single().Content;
        StringAssert.Contains(module, "\"onLevelChange\"");
        StringAssert.Contains(module, "\"onUpdate:stepSize\"");
    }

    [TestMethod]
    public async Task Compile_UsesNpmPublicExportAndValidatesSourcePropTypes()
    {
        var definition = new NpmDefinition("index.d.ts", 0, 1);
        var npm = new NpmVueComponent("reka-ui", "CollapsibleRoot", "reka-ui", "1.0.0", "index.mjs", "index.d.ts", definition,
            new Dictionary<string, NpmVueProp> { ["open"] = new("boolean", true, [], definition) },
            new Dictionary<string, NpmVueEvent>(), new Dictionary<string, NpmVueSlot>());
        var result = await JoltProjectCompiler.CompileAsync([new("App.jazor", """
            @using Npm.RekaUi
            <CollapsibleRoot Open="@(Count > 0)" />
            @code { private int Count = 1; }
            """)], new(NpmComponents: [npm]));

        Assert.AreEqual(0, result.Diagnostics.Count, string.Join(Environment.NewLine, result.Diagnostics));
        StringAssert.Contains(result.Modules.Single().Content, "CollapsibleRoot as");
        StringAssert.Contains(result.Modules.Single().Content, "from \"reka-ui\"");
        StringAssert.Contains(result.Modules.Single().Content, "\"open\"");

        var invalid = await JoltProjectCompiler.CompileAsync([new("App.jazor", """
            @using Npm.RekaUi
            <CollapsibleRoot Open="@(42)" />
            """)], new(NpmComponents: [npm]));
        Assert.AreEqual(0, invalid.Modules.Count);
        var diagnostic = invalid.Diagnostics.Single();
        Assert.AreEqual("CS1503", diagnostic.Id);
        Assert.AreEqual("App.jazor", diagnostic.Location.GetLineSpan().Path);
        Assert.AreEqual(1, diagnostic.Location.GetLineSpan().StartLinePosition.Line);
    }

    [TestMethod]
    public async Task Compile_ValidatesNpmEventAndScopedSlot()
    {
        var definition = new NpmDefinition("index.d.ts", 0, 1);
        var npm = new NpmVueComponent("menu", "Menu", "menu", "1.0.0", "index.mjs", "index.d.ts", definition,
            new Dictionary<string, NpmVueProp>
            {
                ["mode"] = new("\"light\" | \"dark\"", false, ["light", "dark"], definition),
                ["item"] = new("SomeExternalObject", false, [], definition),
            },
            new Dictionary<string, NpmVueEvent> { ["update:open"] = new([[new("value", "boolean")]], definition) },
            new Dictionary<string, NpmVueSlot> { ["default"] = new(false, [[new("scope", "MenuScope",
                new Dictionary<string, string> { ["open"] = "boolean" })]], definition) });
        var options = new JoltCompileOptions(NpmComponents: [npm]);
        var result = await JoltProjectCompiler.CompileAsync([new("App.jazor", """
            @using Npm.Menu
            <Menu Mode="light" @onupdate:open="@Toggle">
                <template #default context="scope">@(!scope.open)</template>
            </Menu>
            @code { private void Toggle(bool value) { } }
            """)], options);
        Assert.AreEqual(0, result.Diagnostics.Count, string.Join(Environment.NewLine, result.Diagnostics));
        var script = result.Modules.Single().Content;
        StringAssert.Contains(script, "\"onUpdate:open\": ((receiver, key) =>");
        StringAssert.Contains(script, "})(this, \"Toggle\")");
        StringAssert.Contains(result.Modules.Single().Content, "!scope[\"open\"]");

        var invalid = await JoltProjectCompiler.CompileAsync([new("App.jazor", """
            @using Npm.Menu
            <Menu Mode="wrong" Item="@(42)" @onupdate:open="@Toggle" />
            @code { private void Toggle(string value) { } }
            """)], options);
        CollectionAssert.AreEquivalent(new[] { "JOLT1006", "JOLT1014", "CS1503" }, invalid.Diagnostics.Select(diagnostic => diagnostic.Id).ToArray());
    }
}
