using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class AstConverterImportedFieldTests
{
    [TestMethod]
    public async Task Convert_ImportedStaticField_ObservesOwnerUpdatesAndRhsEvaluationThroughLiveBinding()
    {
        const string source = """
            using System;

            namespace Demo
            {
                [ECMAScript.ECMAScriptModule("./owner.mjs")]
                public static class OwnerModule
                {
                    public static int Value = 10;

                    public static int Update(Func<int> evaluate) => Value = evaluate();
                }

                [ECMAScript.ECMAScriptModule("./consumer.mjs")]
                public static class ConsumerModule
                {
                    public static int Read() => OwnerModule.Value;

                    private static int ReadValue(in int value) => value;
                    public static int ReadByIn() => ReadValue(in OwnerModule.Value);

                    public static int UpdateFromConsumer(Func<int> evaluate) => OwnerModule.Update(evaluate);
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "ImportedField.cs");
        var compilation = CSharpCompilation.Create(
            "ImportedFieldTests",
            [tree],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static diagnostic => diagnostic.ToString())));

        var root = RepositoryTemp.CreateDirectory("jazor-imported-field-");
        try
        {
            var model = compilation.GetSemanticModel(tree);
            await WriteModuleAsync("Demo.OwnerModule", "owner.mjs");
            await WriteModuleAsync("Demo.ConsumerModule", "consumer.mjs");

            var testPath = Path.Combine(root, "imported-field.test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import assert from "node:assert/strict";
                import { Value, Update } from "./owner.mjs";
                import { Read, ReadByIn, UpdateFromConsumer } from "./consumer.mjs";

                globalThis.__jazorTest("owner writes update the imported binding after each RHS returns", () => {
                    const trace = [];
                    assert.deepEqual([Value, Read(), ReadByIn()], [10, 10, 10]);

                    const fromConsumer = UpdateFromConsumer(() => {
                        trace.push(["consumer RHS", Value, Read()]);
                        return 21;
                    });
                    trace.push(["consumer returned", fromConsumer, Value, Read()]);

                    const fromOwner = Update(() => {
                        trace.push(["owner RHS", Value, Read()]);
                        return 35;
                    });
                    trace.push(["owner returned", fromOwner, Value, Read()]);
                    assert.equal(ReadByIn(), 35);

                    assert.deepEqual(trace, [
                        ["consumer RHS", 10, 10],
                        ["consumer returned", 21, 21, 21],
                        ["owner RHS", 21, 21],
                        ["owner returned", 35, 35, 35],
                    ]);
                });
                """);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);

            async Task WriteModuleAsync(string typeName, string outputPath)
            {
                var type = compilation.GetTypeByMetadataName(typeName);
                Assert.IsNotNull(type);
                var module = await new AstConverter(
                    type,
                    model,
                    new AstConverterOptions(AstConverterProfile.Standard, CurrentModuleOutputPath: outputPath)).Convert();
                Assert.IsNotNull(module);
                await File.WriteAllTextAsync(Path.Combine(root, outputPath), module.ToKnRECMAScript());
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
