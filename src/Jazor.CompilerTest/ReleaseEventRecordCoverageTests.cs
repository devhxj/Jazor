using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ReleaseEventRecordCoverageTests
{
    [TestMethod]
    [DataRow("public readonly record struct Row(int Value);", DisplayName = "Record struct equality")]
    [DataRow("public sealed record Row();", DisplayName = "Empty positional records")]
    [DataRow("public sealed partial record Row(int Value); public sealed partial record Row;", DisplayName = "Partial positional records")]
    [DataRow("public sealed record Row(int Value) { public Row() : this(0) {} }", DisplayName = "Authored constructor")]
    [DataRow("public sealed record Row(int Value) { public int Value { get; init; } = Value; }", DisplayName = "Authored positional storage")]
    [DataRow("public sealed record Row(int Value) { public int Value = Value; }", DisplayName = "Field-backed positional member")]
    [DataRow("public sealed record Row(int[] Value);", DisplayName = "Array member equality")]
    [DataRow("public record Item(int Value); public sealed record Row(Item Value);", DisplayName = "Unsealed nested record")]
    [DataRow("public sealed record Row(string constructor);", DisplayName = "Prototype constructor key")]
    [DataRow("public sealed record Row(string toLocaleString);", DisplayName = "Prototype locale string key")]
    [DataRow("public sealed record Row(string valueOf);", DisplayName = "Prototype value key")]
    [DataRow("public sealed record Row(string hasOwnProperty);", DisplayName = "Prototype own property key")]
    [DataRow("public sealed record Row(string isPrototypeOf);", DisplayName = "Prototype is prototype key")]
    [DataRow("public sealed record Row(string propertyIsEnumerable);", DisplayName = "Prototype enumerability key")]
    [DataRow("public sealed record Row(string __defineGetter__);", DisplayName = "Prototype define getter key")]
    [DataRow("public sealed record Row(string __defineSetter__);", DisplayName = "Prototype define setter key")]
    [DataRow("public sealed record Row(string __lookupGetter__);", DisplayName = "Prototype lookup getter key")]
    [DataRow("public sealed record Row(string __lookupSetter__);", DisplayName = "Prototype lookup setter key")]
    [DataRow("public sealed record Row(string __proto__);", DisplayName = "Prototype mutation key")]
    [DataRow("""public sealed record Row([property: ECMAScriptName("value")] int Value);""", DisplayName = "Attributed positional projection")]
    public async Task StructuralEquality_RejectsUnprovedStorageAtComparison(string declaration)
    {
        var converter = Compile($$"""
            {{declaration}}
            public static bool Compare(Row left, Row right) => left == right;
            """);

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        Assert.AreEqual("left == right", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task EventHandler_OptionalHostReadRequiresAdapter()
    {
        var converter = Compile("""
            public sealed class Source
            {
                public event Action<int>? Changed;
                public void Connect(Host host) => Changed += host.Receive;
            }
            """, """[ECMAScript] public sealed class Host { [ECMAScriptOptional] public extern void Receive(int value); }""");

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        Assert.Contains("requires a call adapter", failure.Message);
        Assert.AreEqual("host.Receive", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("public static extern event Action Changed;", DisplayName = "Extern class event")]
    [DataRow("public static event Action Changed { add {} remove {} }", DisplayName = "Static interface event")]
    [DataRow("event Action Changed { add {} remove {} }", DisplayName = "Default interface event")]
    public async Task EventSubscription_RejectsUnavailableAccessorProtocol(string declaration)
    {
        var owner = declaration.Contains("extern") ? "class" : "interface";
        var receiver = declaration.Contains("static") ? "Source" : "source";
        var converter = Compile($$"""
            public {{owner}} Source { {{declaration}} }
            public static void Connect(Source source, Action handler) => {{receiver}}.Changed += handler;
            """);

        var failure = await Assert.ThrowsAsync<Exception>(converter.Convert);

        Assert.Contains("only abstract instance interface declarations and source-defined class accessors", failure.Message);
    }

    [TestMethod]
    [DataRow("void Handler(out int value)", "'out' parameter 'value'", "Use a shared state object")]
    [DataRow("void Handler(in int value)", "'in' parameter 'value'", "Use a shared state object")]
    [DataRow("void Handler(ref readonly int value)", "'ref readonly' parameter 'value'", "Use a shared state object")]
    [DataRow("ref int Handler()", "by-reference returns ('ref')", "Use a delegate returning a value")]
    [DataRow("ref readonly int Handler()", "by-reference returns ('ref readonly')", "Use a delegate returning a value")]
    public async Task ModuleEvent_ReportsUnsupportedDelegateSignatureAtDeclaration(string signature, string reason, string alternative)
    {
        var converter = Compile($"""
            public delegate {signature};
            public static event Handler? Changed;
            """);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        Assert.Contains(reason, failure.Message);
        Assert.Contains(alternative, failure.Message);
        Assert.AreEqual("Changed", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ModuleEvent_RejectsInstanceStorageAtDeclaration()
    {
        var converter = Compile("public event Action? Changed;", moduleModifier: "sealed");

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        Assert.Contains("Jazor module event 'Changed' must be static", failure.Message);
        Assert.AreEqual("Changed", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task EventInterfaceBinding_RejectsAmbiguousErasedAccessorSlot()
    {
        var converter = Compile("""
            public interface IEvent<T> { event Action<T>? Changed; }
            public sealed class Source : IEvent<int>, IEvent<string>
            {
                event Action<int>? IEvent<int>.Changed { add {} remove {} }
                event Action<string>? IEvent<string>.Changed { add {} remove {} }
            }
            """);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        Assert.Contains("Event 'Changed' has multiple interface bindings with the same erased accessor slot", failure.Message);
        Assert.AreEqual("Source", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    private static AstConverter Compile(string members, string declarations = "", string moduleModifier = "static")
    {
        var tree = CSharpSyntaxTree.ParseText($$"""
            using System;
            using ECMAScript;
            {{declarations}}
            public {{moduleModifier}} class Fixture { {{members}} }
            """, TestMetadataReferences.PreviewParseOptions, "release-event-record.cs");
        var compilation = CSharpCompilation.Create("ReleaseEventRecordCoverage", [tree],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.AsEnumerable()));
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));
    }
}
