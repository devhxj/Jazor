using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class AstConverterEventProtocolTests
{
    [TestMethod]
    public async Task Convert_StaticEvents_ShareOwnerStorageAcrossModules()
    {
        const string source = """
            using System;

            [ECMAScript.ECMAScriptModule("./owner.mjs")]
            public static class Owner
            {
                public static event Action? Changed;
                public static bool Raise()
                {
                    var snapshot = Changed;
                    snapshot?.Invoke();
                    return snapshot != null;
                }

                public class Runtime
                {
                    public static event Action? Changed;
                    public static bool Raise()
                    {
                        var snapshot = Changed;
                        snapshot?.Invoke();
                        return snapshot != null;
                    }
                }

                public class Derived : Runtime { }
            }

            [ECMAScript.ECMAScriptModule("./consumer.mjs")]
            public static class Consumer
            {
                public static void Subscribe(Action handler) => Owner.Changed += handler;
                public static void Unsubscribe(Action handler) => Owner.Changed -= handler;
                public static void SubscribeRuntime(Action handler) => Owner.Derived.Changed += handler;
                public static void UnsubscribeRuntime(Action handler) => Owner.Runtime.Changed -= handler;
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Raise, Runtime } from "./owner.mjs";
            import { Subscribe, Unsubscribe, SubscribeRuntime, UnsubscribeRuntime } from "./consumer.mjs";

            globalThis.__jazorTest("static event owners share snapshots across modules", () => {
                for (const [add, remove, raise] of [
                    [Subscribe, Unsubscribe, Raise],
                    [SubscribeRuntime, UnsubscribeRuntime, Runtime.Raise],
                ]) {
                    const trace = [];
                    const repeated = () => trace.push("repeated");
                    const mutation = () => { trace.push("mutation"); remove(repeated); };
                    assert.equal(raise(), false);
                    add(repeated);
                    add(mutation);
                    add(repeated);
                    remove(repeated);
                    add(repeated);
                    assert.equal(raise(), true);
                    assert.deepEqual(trace, ["repeated", "mutation", "repeated"]);
                    trace.length = 0;
                    assert.equal(raise(), true);
                    assert.deepEqual(trace, ["repeated", "mutation"]);
                    remove(mutation);
                    assert.equal(raise(), false);
                }
            });
            """, ("Owner", "owner.mjs"), ("Consumer", "consumer.mjs"));
    }

    private static async Task RunScenarioAsync(string source, string script, params (string Type, string OutputPath)[] modules)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "EventProtocol.cs");
        var compilation = CSharpCompilation.Create("EventProtocolTests", [tree],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static diagnostic => diagnostic.ToString())));

        var root = RepositoryTemp.CreateDirectory("jazor-event-protocol-");
        try
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var (typeName, outputPath) in modules)
            {
                var type = compilation.GetTypeByMetadataName(typeName);
                Assert.IsNotNull(type);
                var options = new AstConverterOptions(AstConverterProfile.Standard, CurrentModuleOutputPath: outputPath);
                var converter = new AstConverter(type, model, options);
                var module = await converter.Convert();
                Assert.IsNotNull(module);
                var js = module.ToKnRECMAScript();
                Assert.AreEqual(js, (await new AstConverter(type, model, options).Convert())?.ToKnRECMAScript());
                await File.WriteAllTextAsync(Path.Combine(root, outputPath), js);
            }

            var testPath = Path.Combine(root, "event.test.mjs");
            await File.WriteAllTextAsync(testPath, script);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
