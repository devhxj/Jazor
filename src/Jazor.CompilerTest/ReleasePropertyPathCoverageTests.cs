using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public void PropertySelector_ValidatesAnIndexerAndAClosedMethodUsingTheirBoundDelegateTypes()
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using System;
            using ECMAScript;
            public record Payload(string Label);
            public record Row([property: ECMAScriptRequiredRead] string Name, string[] Items, Payload[] Payloads);
            public sealed class Host
            {
                public string this[[ECMAScriptPropertyPath(true, IndirectRead = false)] Func<Row, string> selector] => "";
                public string Key([ECMAScriptPropertyPath(true)] Func<Row, string> selector) => "";
                public string Path([ECMAScriptPropertyPath(ArrayIndices = false)] Func<Row, string> selector) => "";
                public string Plain([ECMAScriptPropertyPath(true, RequirePlainRecord = true)] Func<Row, Payload[]> selector) => "";
                public void ActionKey([ECMAScriptPropertyPath] Action<Row> selector) { }
                public void Run()
                {
                    _ = this[row => row.Name];
                    _ = Key(row => row.Name);
                    _ = Path(row => row.Items[0]);
                    ActionKey(row => { return; });
                    _ = Plain(row => row.Payloads);
                }
            }
            """, TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("BoundPropertySelectors", [tree], TestMetadataReferences.Net11
            .Add(MetadataReference.CreateFromFile(typeof(ECMAScript.Number).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        var model = compilation.GetSemanticModel(tree);
        var arguments = tree.GetRoot().DescendantNodes().OfType<ArgumentSyntax>()
            .Where(argument => argument.Expression is LambdaExpressionSyntax)
            .Select(argument => Assert.IsInstanceOfType<IArgumentOperation>(model.GetOperation(argument))).ToArray();

        Assert.HasCount(5, arguments);
        Assert.IsInstanceOfType<IPropertyReferenceOperation>(arguments[0].Parent);
        Assert.IsNull(PropertyPathSelector.Read(arguments[0], out var indexerKey));
        Assert.AreEqual("Name", indexerKey);
        Assert.IsNull(PropertyPathSelector.Read(arguments[1], out var methodKey));
        Assert.AreEqual("Name", methodKey);
        Assert.AreEqual("This operation does not support indexed paths.", PropertyPathSelector.GetError(arguments[2]));
        Assert.Contains("requires a lambda selecting structural record data properties", PropertyPathSelector.GetError(arguments[3])!);
        Assert.Contains("Passive Vue model property 'Payloads[]' must preserve its authored type",
            PropertyPathSelector.GetError(arguments[4])!);
    }

    [TestMethod]
    public async Task PropertySelector_RejectsPropertyRootedInAnOuterLambdaParameter()
    {
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg1")]
                public static extern string Key([ECMAScriptPropertyPath(true)] Func<M.Row, string> selector);
            }

            public static class M
            {
                public sealed record Row(string Name);
                public static Func<Row, string> Run() => outer => Host.Key(inner => outer.Name);
            }
            """));

        Assert.Contains("requires a lambda selecting structural record data properties", failure.Message);
        Assert.AreEqual("inner => outer.Name",
            failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("First", "Terminal")]
    [DataRow("Terminal", "Second")]
    public async Task IndexedSelector_DoesNotTreatAOneSidedRecursivePairAsTheSameShape(string firstLink, string secondLink)
    {
        var script = await Compile($$"""
            using System;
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
                public sealed record First({{firstLink}}[] Link, Second[] Route, string Label);
                public sealed record Second({{secondLink}}[] Link, Second[] Route, string Label);
                public sealed record Terminal(int Label);

                public static string Run(Root root) =>
                    Host.Select(root, value => value.Items[0].Route[1].Label);
            }
            """);

        Assert.Contains("\"Items[0].Route[1].Label\"", script);
    }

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
