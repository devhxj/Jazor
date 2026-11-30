using Acornima;
using Acornima.Ast;
using ECMAScript;
using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class SemanticWalkerComputedObjectKeyTests
{
    [TestMethod]
    public async Task Visit_StructuralInitializersWithComputedKeys_PreserveEvaluationAndOwnPropertiesOnNodeApi()
    {
        var block = GetBlockOperation(
            """
            using System;
            using System.Collections;
            using System.ComponentModel;
            using ECMAScript;
            using static ECMAScript.Vue;

            [ECMAScript]
            [Description("@#")]
            sealed record IndexerBag
            {
                [Description("@#shared")]
                public string Direct { get; init; }

                [Spread]
                public IndexerBag Rest { get; init; }

                public string this[string key] { set { } }
                public string this[int key] { set { } }
                public string this[Symbol key] { set { } }
            }

            [ECMAScript]
            [Description("@#")]
            sealed record AddBag : IEnumerable
            {
                public void Add(string key, string value) { }
                public void Add(int key, string value) { }
                public IEnumerator GetEnumerator() => throw new NotSupportedException();
            }

            static class TestClass
            {
                public static (IndexerBag, AddBag, VueDictionary, VueDictionary) Build(
                    Func<string, string> key, Func<int, int> index, Func<string, string> value,
                    Func<IndexerBag> spread, Func<Symbol> symbol)
                {
                    var fromIndexers = new IndexerBag
                    {
                        Direct = value("direct"),
                        [key("shared")] = value("before-spread"),
                        Rest = spread(),
                        [key("shared")] = value("after-spread"),
                        [index(7)] = value("numeric-indexer"),
                        [symbol()] = value("symbol-indexer"),
                        [key("__proto__")] = value("prototype-indexer")
                    };
                    var fromAdds = new AddBag
                    {
                        { key("shared"), value("first-add") },
                        { index(7), value("numeric-add") },
                        { key("7"), value("overwrite-numeric-add") },
                        { key("shared"), value("last-add") },
                        { key("__proto__"), value("prototype-add") }
                    };
                    var nullableIndexer = new VueDictionary
                    {
                        [key("omit-index")] = null, ["__proto__"] = "literal"
                    };
                    var nullableAdd = new VueDictionary
                    {
                        { key("omit-add"), null }, { "__proto__", "literal" }
                    };
                    return (fromIndexers, fromAdds, nullableIndexer, nullableAdd);
                }
            }
            """);
        var script = new SemanticWalker(true).Visit(block, new SenseArgument())?.ToKnRECMAScript();
        Assert.IsNotNull(script);

        var module = "function build(key, index, value, spread, symbol) " + script + """

            globalThis.__jazorTest("computed object initializer keys", () => {
              const trace = [];
              const token = Symbol("indexer");
              const { Item1: fromIndexers, Item2: fromAdds, Item3: nullableIndexer, Item4: nullableAdd } = build(
                key => (trace.push("key:" + key), key),
                index => (trace.push("index:" + index), index),
                value => (trace.push("value:" + value), value),
                () => {
                  trace.push("spread");
                  return {
                    shared: "spread value",
                    spreadOnly: "copied",
                    get copied() { trace.push("spread:get copied"); return true; }
                  };
                },
                () => (trace.push("symbol"), token)
              );
              const expected = [
                "value:direct", "key:shared", "value:before-spread", "spread", "spread:get copied",
                "key:shared", "value:after-spread", "index:7", "value:numeric-indexer", "symbol",
                "value:symbol-indexer", "key:__proto__", "value:prototype-indexer",
                "key:shared", "value:first-add", "index:7", "value:numeric-add",
                "key:7", "value:overwrite-numeric-add", "key:shared", "value:last-add",
                "key:__proto__", "value:prototype-add", "key:omit-index", "key:omit-add"
              ];
              if (JSON.stringify(trace) !== JSON.stringify(expected))
                throw new Error("unexpected evaluation order: " + JSON.stringify(trace));
              if (fromIndexers.shared !== "after-spread" || fromIndexers[7] !== "numeric-indexer" ||
                  fromIndexers[token] !== "symbol-indexer" || fromIndexers.spreadOnly !== "copied" ||
                  fromIndexers.copied !== true)
                throw new Error("unexpected indexer values: " + JSON.stringify(fromIndexers));
              const keys = Object.keys(fromIndexers);
              if (keys.join(",") !== "7,shared,spreadOnly,copied,__proto__")
                throw new Error("unexpected string keys: " + JSON.stringify(keys));
              if (fromAdds.shared !== "last-add" || fromAdds[7] !== "overwrite-numeric-add")
                throw new Error("unexpected Add values: " + JSON.stringify(fromAdds));
              for (const bag of [nullableIndexer, nullableAdd])
                if (Object.keys(bag).join(",") !== "__proto__") throw new Error("null entry was retained");
              for (const [bag, value] of [[fromIndexers, "prototype-indexer"], [fromAdds, "prototype-add"],
                                          [nullableIndexer, "literal"], [nullableAdd, "literal"]]) {
                const descriptor = Object.getOwnPropertyDescriptor(bag, "__proto__");
                if (descriptor?.value !== value || Object.getPrototypeOf(bag) !== Object.prototype)
                  throw new Error("expected __proto__ to be an own data property");
              }
            });
            """;
        _ = new Parser().ParseModule(module);

        var root = RepositoryTemp.CreateDirectory("jazor-computed-object-keys-");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var path = Path.Combine(root, "computed-object-keys.test.mjs");
            await System.IO.File.WriteAllTextAsync(path, module, timeout.Token);
            await NodeModuleRunner.RunAsync(root, path, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(true, DisplayName = "Object indexer key")]
    [DataRow(false, DisplayName = "Object Add key")]
    public void Visit_StructuralInitializerWithObjectParameter_RejectsEvenAStringArgument(bool useIndexer)
    {
        var block = GetBlockOperation(
            $$"""
            using System;
            using System.Collections;
            using System.ComponentModel;
            using ECMAScript;

            [ECMAScript]
            [Description("@#")]
            sealed record ObjectBag : IEnumerable
            {
                public string this[object key] { set { } }
                public void Add(object key, string value) { }
                public IEnumerator GetEnumerator() => throw new NotSupportedException();
            }

            static class TestClass
            {
                public static ObjectBag Build(string key)
                {
                    return new ObjectBag { {{(useIndexer ? "[key] = \"value\"" : "{ key, \"value\" }")}} };
                }
            }
            """);

        var exception = Assert.ThrowsExactly<OperationTransformationException>(() =>
            new SemanticWalker(true).Visit(block, new SenseArgument()));

        StringAssert.Contains(
            exception.Message,
            useIndexer ? "object-literal indexer initialization" : "Object-literal collection initializer");
        Assert.AreEqual(useIndexer ? "key" : "{ key, \"value\" }",
            exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public void Visit_ComputedIdentifierMatchingInferredMember_KeepsDefaultBeforeAuthoredKey()
    {
        var block = GetBlockOperation(
            """
            using System.ComponentModel;
            using ECMAScript.Contract;
            sealed record Shape(int Count);
            sealed record Options<T>
            {
                public string[] this[string key] { set { } }
                [Props, Description("@#props")] public string[] Props { get; init; }
            }
            static class TestClass
            {
                public static Options<Shape> Build(string props)
                {
                    return new Options<Shape> { [props] = new[] { "override" } };
                }
            }
            """);
        var creation = block.Descendants().OfType<IObjectCreationOperation>().Single();
        var expression = Assert.IsInstanceOfType<ObjectExpression>(
            new SemanticWalker(true).Visit(creation, new SenseArgument()));
        Assert.HasCount(2, expression.Properties);
        Assert.AreEqual("props", Assert.IsInstanceOfType<Identifier>(
            Assert.IsInstanceOfType<ObjectProperty>(expression.Properties[0]).Key).Name);
        var property = Assert.IsInstanceOfType<ObjectProperty>(expression.Properties[1]);
        Assert.IsTrue(property.Computed);
        Assert.AreEqual("props", Assert.IsInstanceOfType<Identifier>(property.Key).Name);
        var origin = Assert.IsInstanceOfType<SourceOrigin>(property.Key.UserData);
        var keySpan = creation.Descendants().OfType<IParameterReferenceOperation>().Single().Syntax.GetLocation().GetLineSpan();
        Assert.AreEqual((keySpan.Path, keySpan.StartLinePosition.Line, keySpan.StartLinePosition.Character),
            (origin.SourcePath, origin.StartLine, origin.StartColumn));
    }

    [TestMethod]
    public void Visit_NumberKeyWithUnmappedConversion_ReportsTheAuthoredCast()
    {
        var block = GetBlockOperation(
            """
            using ECMAScript;
            readonly struct CustomKey
            {
                public static explicit operator CustomKey(int value) => throw new System.Exception();
                public static explicit operator Number(CustomKey value) => 42;
            }
            sealed record Bag { public int this[Number key] { set { } } }
            static class TestClass
            {
                public static Bag Build() { return new Bag { [(Number)(CustomKey)7] = 1 }; }
            }
            """);

        var exception = Assert.ThrowsExactly<OperationTransformationException>(() =>
            new SemanticWalker(true).Visit(block, new SenseArgument()));

        StringAssert.Contains(exception.Message, "explicit whitelist/ECMAScript mapping");
        Assert.AreEqual("(CustomKey)7",
            exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    private static IBlockOperation GetBlockOperation(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "Keys.cs");
        var compilation = CSharpCompilation.Create(
            "Jazor.CompilerTest",
            [tree],
            TestMetadataReferences.Net11
                .Add(MetadataReference.CreateFromFile(typeof(Global).Assembly.Location))
                .Add(MetadataReference.CreateFromFile(typeof(Vue.VueDictionary).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.HasCount(0, errors, string.Join(Environment.NewLine, errors.Select(static error => error.ToString())));

        var method = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(static candidate => candidate.Identifier.ValueText == "Build");
        return Assert.IsInstanceOfType<IBlockOperation>(compilation.GetSemanticModel(tree).GetOperation(method.Body!));
    }
}
