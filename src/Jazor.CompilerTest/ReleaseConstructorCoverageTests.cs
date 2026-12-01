using Acornima;
using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public async Task Convert_ModuleAndMemberExpressionBodiedStaticConstructors_InitializeInOrder()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                private static int seed = 2;
                static TestModule() => seed += 3;
                public static int Run() => new Probe().Value;
                public sealed class Probe
                {
                    private static int count = seed;
                    static Probe() => count *= 2;
                    public int Value { get; } = ++count;
                }
            }
            """, 11);
    }

    [TestMethod]
    public async Task Convert_SplitConcreteOverrideAccessors_PreserveInheritedDispatch()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                public static int Run()
                {
                    Base value = new Leaf();
                    value.GetterFirst = 4;
                    int first = value.GetterFirst;
                    value.SetterFirst = 3;
                    return first * 100 + value.SetterFirst;
                }

                public class Base
                {
                    protected int stored;
                    public virtual int GetterFirst { get => stored; set => stored = value * 2; }
                    public virtual int SetterFirst { get => stored + 1; set => stored = value; }
                }

                public sealed class Leaf : Base
                {
                    public override int GetterFirst => stored + 3;
                    public override int SetterFirst { set => stored = value * 5; }
                }
            }
            """, 1116);
    }

    [TestMethod]
    public async Task Convert_ImplicitConstructorChain_ReportsInitializedAutoPropertyObservedThroughHelper()
    {
        var converter = CreateConverter("""
            public static class TestModule
            {
                public class Root
                {
                    public int Observed;
                    public Root() { Observed = Observe(); }
                    private int Observe() => VirtualValue;
                    protected virtual int VirtualValue => 0;
                }
                public class Middle : Root { }
                public sealed class Leaf : Middle
                {
                    private int Value { get; } = 47;
                    protected override int VirtualValue => Value;
                }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);
        Assert.Contains("requires pre-base instance initialization", failure.Message);
        Assert.AreEqual("= 47", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("System.Func<int> read = ReadLocal; Observed = read(); int ReadLocal() => Read();",
        DisplayName = "Local function converted to a delegate")]
    [DataRow("Observed = ((System.Func<int>)(() => Read()))();", DisplayName = "Immediately invoked lambda")]
    public async Task Convert_BaseConstructorDelegateUse_ReportsObservedDerivedInitializer(string constructorBody)
    {
        var converter = CreateConverter($$"""
            public static class TestModule
            {
                public class Base
                {
                    public int Observed;
                    public Base() { {{constructorBody}} }
                    protected virtual int Read() => 0;
                }
                public sealed class Leaf : Base
                {
                    private int value = 29;
                    protected override int Read() => value;
                }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);
        Assert.Contains("requires pre-base instance initialization", failure.Message);
        Assert.AreEqual("= 29", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_OverloadedRefReadonlyConstructor_ReportsParameter()
    {
        var converter = CreateConverter("""
            public static class TestModule
            {
                public sealed class Probe
                {
                    public Probe() { }
                    public Probe(ref readonly int value) { }
                }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);
        Assert.Contains("does not support ref readonly parameter 'value'", failure.Message);
        Assert.AreEqual("ref readonly int value", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_NamedSourceConstructorAndNestedFieldInitializer_PreserveEvaluationOrder()
    {
        await AssertRuntimeResult("""
            public static class TestModule
            {
                public static int Run()
                {
                    int order = 0;
                    int Step(int digit)
                    {
                        order = order * 10 + digit;
                        return digit;
                    }

                    var item = new Item(second: Step(1), first: Step(2))
                    {
                        Child = { Value = Step(3) },
                        Replacement = new Child { Value = Step(4) }
                    };
                    return order * 10000 + item.Value * 100 + item.Child.Value * 10 + item.Replacement.Value;
                }

                public sealed class Child { public int Value; }

                public sealed class Item
                {
                    public readonly Child Child = new();
                    public Child Replacement { get; set; } = new();
                    public int Value { get; }
                    public Item(int first, int second) => Value = first * 10 + second;
                    public Item(string text) => Value = text.Length;
                }
            }
            """, 12342134);
    }

    private static async Task AssertRuntimeResult(string source, int expected, string? partialSource = null)
    {
        var converter = CreateConverter(source, out var compilation, partialSource);
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        stream.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(null, isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            Assert.AreEqual(expected, assembly.GetType("TestModule")!.GetMethod("Run")!.Invoke(null, null));
        }
        finally
        {
            context.Unload();
        }

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var root = Path.Combine(RepositoryTemp.Root, "release-constructor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module.ToKnRECMAScript());
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import assert from "node:assert/strict";
                import { Run } from "./module.mjs";
                globalThis.__jazorTest("matches CLR construction behavior", () => assert.equal(Run(), {{expected}}));
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AstConverter CreateConverter(string source, out CSharpCompilation compilation, string? partialSource = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "ReleaseConstructorCoverage.cs");
        compilation = CSharpCompilation.Create(
            "ReleaseConstructorCoverage_" + Guid.NewGuid().ToString("N"),
            partialSource is null ? [tree] : [tree, CSharpSyntaxTree.ParseText(
                partialSource, TestMetadataReferences.PreviewParseOptions, path: "ReleaseConstructorCoverage.Partial.cs")],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.HasCount(0, errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        var module = compilation.GetTypeByMetadataName("TestModule");
        Assert.IsNotNull(module);
        return new AstConverter(module, compilation.GetSemanticModel(tree));
    }
}
