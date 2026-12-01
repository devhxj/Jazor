using Jazor.NodeHost;
using Acornima;
using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class AstConverterConstructorRefOutScenarioTests
{
    [TestMethod]
    public async Task ConvertModule_SingleConstructorRefAndOut_PreservesWriteBackOnEveryReturnPath()
    {
        const string scenarioId = "ast-converter.constructor-ref-out.runtime";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static int Run(int start)
                {
                    var current = start;
                    var probe = new Probe(ref current, out var observed);
                    return probe.Marker * 100 + current * 10 + observed;
                }

                public static int RunNamed(int start)
                {
                    var current = start;
                    var probe = new Probe(observed: out var observed, value: ref current);
                    return probe.Marker * 100 + current * 10 + observed;
                }

                public sealed class Probe
                {
                    public int Marker;

                    public Probe(ref int value, out int observed, int marker = 1)
                    {
                        if (value < 0)
                        {
                            Marker = 4;
                            observed = 7;
                            return;
                        }

                        value += 2;
                        Marker = marker;
                        observed = value;
                    }
                }
            }
            """,
            scenarioId);

        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "constructor(value, observed, marker = 1, $jazorRefOut)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-constructor-ref-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "constructor-ref-out.mjs");
            var testPath = Path.Combine(root, "constructor-ref-out.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Run, RunNamed } from "./constructor-ref-out.mjs";

                globalThis.__jazorTest("member constructors write ref and out values through the compiler sink", () => {
                  if (Run(3) !== 155)
                    throw new Error(`positive path: ${Run(3)}`);
                  if (Run(-2) !== 387)
                    throw new Error(`early return path: ${Run(-2)}`);
                  if (RunNamed(3) !== 155)
                    throw new Error(`named positive path: ${RunNamed(3)}`);
                  if (RunNamed(-2) !== 387)
                    throw new Error(`named early return path: ${RunNamed(-2)}`);
                });
                """,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_ConstructorRefOut_DoesNotRewriteNestedLocalFunctionReturns()
    {
        const string scenarioId = "ast-converter.constructor-ref-out.nested-callable";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static int Run(int start)
                {
                    var value = start;
                    var probe = new Probe(ref value, out var observed);
                    return probe.Marker * 100 + value * 10 + observed;
                }

                public sealed class Probe
                {
                    public int Marker;

                    public Probe(ref int value, out int observed)
                    {
                        static int Normalize(int candidate)
                        {
                            if (candidate < 0)
                                return -candidate;
                            return candidate;
                        }

                        if (value < 0)
                        {
                            observed = Normalize(value);
                            return;
                        }

                        value = Normalize(value) + 2;
                        Marker = 1;
                        observed = value;
                    }
                }
            }
            """,
            scenarioId);

        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "function Normalize(candidate)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "return -candidate", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "$jazorRefOut[0] = value.value", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public async Task ConvertModule_ConstructorParams_PacksExplicitAndExpandedArguments()
    {
        const string scenarioId = "ast-converter.single-constructor-params";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                private static int Next(ref int value) => ++value;

                public static int Run(int start)
                {
                    var value = start;
                    var empty = new Probe();
                    var expanded = new Probe(Next(ref value), Next(ref value), Next(ref value));
                    var sameArity = new Probe(2, 3);
                    var explicitArray = new Probe(new[] { 7 });
                    var derived = new Derived();
                    var implicitDerived = new ImplicitDerived();
                    var optionalDerived = new OptionalDerived();
                    return empty.Marker * 100000 + expanded.Marker * 10000
                        + explicitArray.Marker * 1000 + derived.Marker * 100
                        + implicitDerived.Marker * 10 + optionalDerived.Marker
                        + sameArity.Marker * 1000000;
                }

                public class Probe
                {
                    public int Marker;

                    public Probe(int first, int second) => Marker = first + second;

                    public Probe(params int[] values)
                    {
                        Marker = values.Length == 0 ? 0 : values[values.Length - 1];
                    }
                }

                public sealed class Derived : Probe
                {
                    public Derived() : base(2, 3, 4) { }
                }

                public sealed class ImplicitDerived : Probe { }

                public class OptionalBase
                {
                    public int Marker;

                    public OptionalBase(int marker = 6, params int[] values)
                    {
                        Marker = marker + values.Length;
                    }
                }

                public sealed class OptionalDerived : OptionalBase { }
            }
            """,
            scenarioId);

        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-constructor-params-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), script);
            var testPath = Path.Combine(root, "constructor-params.test.mjs");
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Run } from "./module.mjs";

                globalThis.__jazorTest("constructor overloads receive a packed array through the symbol selector", () => {
                  const result = Run(1);
                  if (result !== 5047406)
                    throw new Error(`constructor params result: ${result}`);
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

    [TestMethod]
    public async Task ConvertModule_ThisConstructorChain_EvaluatesArgumentsAndBodiesInOrder()
    {
        const string scenarioId = "ast-converter.this-constructor-chain";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                private static string trace = "";
                private static int Log(string label, int value)
                {
                    trace += label;
                    return value;
                }

                public static string Run()
                {
                    trace = "";
                    var standalone = new Standalone();
                    var derived = new Derived();
                    return trace + ":" + standalone.Value + ":" + derived.Value;
                }

                public class Base
                {
                    public int Value;
                    public Base(int value) => Value = Log("B", value);
                }

                public sealed class Derived : Base
                {

                    public Derived() : this(Log("A", 1)) => Log("D", 0);
                    public Derived(int value) : this(second: Log("Y", value), first: Log("X", value + 1))
                    {
                        Log("C", 0);
                    }
                    public Derived(string value) : base(99) { }
                    public Derived(int first, int second, int offset = 3) : base(Log("S", first + second + offset))
                    {
                        Value += 7;
                        Log("E", 0);
                    }
                }

                public sealed class Standalone
                {
                    private int field = Log("G", 4);
                    public int Value;
                    public Standalone() : this(Log("H", 2)) => Log("J", 0);
                    public Standalone(int value) => Value = Log("I", value + field);
                }
            }
            """,
            scenarioId);

        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-this-constructor-chain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), script);
            var testPath = Path.Combine(root, "this-constructor-chain.test.mjs");
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Run } from "./module.mjs";

                globalThis.__jazorTest("this chain evaluates constructor bodies and arguments once", () => {
                  const result = Run();
                  if (result !== "HGIJAYXSBECD:6:13")
                    throw new Error(`constructor chain result: ${result}`);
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

    [TestMethod]
    public async Task ConvertModule_ThisConstructorChainWithDerivedInitializer_DiagnosesBeforeLosingPreBaseOrdering()
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                private static string trace = "";
                private static int Mark(string step, int value)
                {
                    trace += step;
                    return value;
                }

                public static string Run()
                {
                    trace = "";
                    var instance = new Derived();
                    return trace + ":" + instance.Observed;
                }

                public class Base
                {
                    public int Observed;
                    public Base(int value)
                    {
                        Mark("B", value);
                        Observed = Read();
                    }
                    public virtual int Read() => 0;
                }

                public sealed class Derived : Base
                {
                    private int field = Mark("F", 3);
                    public int Property { get; } = Mark("P", 4);
                    public Derived() : this(Mark("T", 2)) { Mark("O", 0); }
                    public Derived(int value) : base(Mark("S", value)) { Mark("D", 0); }
                    public override int Read() => field + Property;
                }
            }
            """,
            "ast-converter.this-chain-derived-initializer");

        using var assemblyStream = new MemoryStream();
        var result = fixture.SemanticModel.Compilation.Emit(assemblyStream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        assemblyStream.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(name: null, isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(assemblyStream);
            var run = assembly.GetType("TestModule")!.GetMethod("Run")!;
            Assert.AreEqual("TFPSBDO:7", run.Invoke(null, null));
        }
        finally
        {
            context.Unload();
        }

        var exception = await Assert.ThrowsExactlyAsync<OperationTransformationException>(
            new AstConverter(fixture.Module, fixture.SemanticModel).Convert);

        StringAssert.Contains(exception.Message, "requires pre-base instance initialization", StringComparison.Ordinal);
        Assert.AreEqual(": this(Mark(\"T\", 2))", exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_DerivedInitializer_EvaluatesBeforeBaseArguments()
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                private static int trace;
                private static int Mark(int digit) => trace = trace * 10 + digit;
                public static int Run()
                {
                    trace = 0;
                    var instance = new Derived();
                    return trace + instance.Value;
                }

                public class Base
                {
                    public Base(int ignored) { Mark(3); }
                }

                public sealed class Derived : Base
                {
                    public int Value { get; } = Mark(1);
                    public Derived() : base(Mark(2)) { Mark(4); }
                }
            }
            """,
            "ast-converter.derived-initializer-order");

        using var stream = new MemoryStream();
        var result = fixture.SemanticModel.Compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        stream.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(name: null, isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            Assert.AreEqual(1235, assembly.GetType("TestModule")!.GetMethod("Run")!.Invoke(null, null));
        }
        finally
        {
            context.Unload();
        }

        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        var root = Path.Combine(RepositoryTemp.Root, "jazor-derived-initializer-order-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module!.ToKnRECMAScript());
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import assert from "node:assert/strict";
                import { Run } from "./module.mjs";
                globalThis.__jazorTest("derived initializer evaluation precedes base arguments", () => assert.equal(Run(), 1235));
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(true, DisplayName = "Base constructor reads the derived field through an override")]
    [DataRow(false, DisplayName = "Base constructor reads a constant through an override")]
    public async Task ConvertModule_DerivedInitializer_RejectsOnlyObservedPreBaseStorage(bool readsField)
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static int Run() => new Derived().Observed;
                public class Base
                {
                    public int Observed;
                    public Base() { Observed = Read(); }
                    public virtual int Read() => 0;
                }
                public sealed class Derived : Base
                {
                    private int field = 7;
                    public override int Read() => field;
                }
            }
            """.Replace("=> field;", readsField ? "=> field;" : "=> 7;", StringComparison.Ordinal),
            "ast-converter.base-observes-derived-initializer");

        using var stream = new MemoryStream();
        var result = fixture.SemanticModel.Compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        stream.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(name: null, isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            Assert.AreEqual(7, assembly.GetType("TestModule")!.GetMethod("Run")!.Invoke(null, null));
        }
        finally
        {
            context.Unload();
        }

        if (!readsField)
        {
            var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
            var root = Path.Combine(RepositoryTemp.Root, "jazor-safe-derived-initializer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module!.ToKnRECMAScript());
                var testPath = Path.Combine(root, "module.test.mjs");
                await File.WriteAllTextAsync(testPath, """
                    import assert from "node:assert/strict";
                    import { Run } from "./module.mjs";
                    globalThis.__jazorTest("safe override during base construction", () => assert.equal(Run(), 7));
                    """);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
            return;
        }

        var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(
            new AstConverter(fixture.Module, fixture.SemanticModel).Convert);
        Assert.Contains("requires pre-base instance initialization", failure.Message);
        Assert.AreEqual("= 7", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("Observed = Probe(0);", true, 7, "return _storage;", DisplayName = "Private helper dispatches on the base receiver")]
    [DataRow("Observed = Probe(2);", true, 7, "return _storage;", DisplayName = "Recursive private helper reaches virtual dispatch")]
    [DataRow("Observed = new Base(4).Probe(0);", false, 4, "return _storage;", DisplayName = "Private helper dispatches on another receiver")]
    [DataRow("System.Func<int> unused = () => Read(); Observed = 4;", false, 4, "return _storage;", DisplayName = "Deferred virtual call is never invoked")]
    [DataRow("System.Func<int> read = () => Read(); Observed = read();", true, 7, "return _storage;", DisplayName = "Invoked lambda dispatches virtually")]
    [DataRow("Observed = ((System.Func<int>)(() => Read()))();", true, 7, "return _storage;", DisplayName = "Immediately invoked lambda dispatches virtually")]
    [DataRow("int ReadLocal() => Read(); Observed = ReadLocal();", true, 7, "return _storage;", DisplayName = "Invoked local function dispatches virtually")]
    [DataRow("int ReadLocal() => Read(); System.Func<int> read = ReadLocal; Observed = read();", true, 7, "return _storage;", DisplayName = "Local function invoked through a delegate")]
    [DataRow("Observed = Read();", true, 7, "System.Func<int> read = () => _storage; return read();", DisplayName = "Invoked override lambda reads derived storage")]
    [DataRow("Observed = Read();", false, 4, "System.Func<int> unused = () => _storage; return 4;", DisplayName = "Unused override lambda does not read derived storage")]
    public async Task ConvertModule_BaseConstructorPrivateHelper_ChecksDispatchOnCurrentReceiver(
        string constructorBody, bool requiresPreBaseStorage, int expected, string overrideBody)
    {
        var fixture = CompileModule($$"""
            public static class TestModule
            {
                public static int Run() => new Derived().Observed;
                public class Base
                {
                    public int Observed;
                    public Base() { {{constructorBody}} }
                    public Base(int value) { Observed = value; }
                    private int Probe(int depth) => depth > 0 ? Probe(depth - 1) : Read();
                    public virtual int Read() => Observed;
                }
                public sealed class Derived : Base
                {
                    private int _storage = 7;
                    public override int Read() { {{overrideBody}} }
                }
            }
            """, "ast-converter.base-private-helper");

        using var stream = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(stream);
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

        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        if (requiresPreBaseStorage)
        {
            var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);
            Assert.Contains("requires pre-base instance initialization", failure.Message);
            Assert.AreEqual("= 7", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
            return;
        }

        var module = await converter.Convert();
        var root = Path.Combine(RepositoryTemp.Root, "jazor-base-private-helper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module!.ToKnRECMAScript());
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import assert from "node:assert/strict";
                import { Run } from "./module.mjs";
                globalThis.__jazorTest("safe base constructor dispatch", () => assert.equal(Run(), {{expected}}));
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("Value = 4", false, true, 11, DisplayName = "Simple assignment invokes setter only")]
    [DataRow("Observed = Value", true, false, 7, DisplayName = "Property read invokes getter only")]
    [DataRow("Value += 4", false, true, 11, DisplayName = "Compound assignment invokes both accessors")]
    [DataRow("Value++", true, false, 8, DisplayName = "Increment invokes both accessors")]
    [DataRow("Value = 4", true, false, 4, DisplayName = "Simple assignment skips getter")]
    public async Task ConvertModule_BaseConstructorPropertyAccess_ChecksDispatchedAccessors(
        string expression, bool getterReadsField, bool setterReadsField, int expected)
    {
        var fixture = CompileModule($$"""
            public static class TestModule
            {
                public static int Run() => new Derived().Observed;
                public class Base
                {
                    public int Observed;
                    public Base() { {{expression}}; }
                    public virtual int Value { get => 7; set => Observed = value; }
                }
                public sealed class Derived : Base
                {
                    private int _storage = 7;
                    public override int Value
                    {
                        get => {{(getterReadsField ? "_storage" : "7")}};
                        set => Observed = {{(setterReadsField ? "_storage + 4" : "value")}};
                    }
                }
            }
            """, "ast-converter.base-property-access");

        using var stream = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(stream);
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

        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        if (expected != 4)
        {
            var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);
            Assert.Contains("requires pre-base instance initialization", failure.Message);
            Assert.AreEqual("= 7", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
            return;
        }

        var module = await converter.Convert();
        var root = Path.Combine(RepositoryTemp.Root, "jazor-base-property-access-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module!.ToKnRECMAScript());
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import assert from "node:assert/strict";
                import { Run } from "./module.mjs";
                globalThis.__jazorTest("setter does not call the overridden getter", () => assert.equal(Run(), 4));
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_ThisConstructorChainWithCycle_ReportsRoslynErrorAtInitializer()
    {
        var tree = CSharpSyntaxTree.ParseText(
            """
            public static class TestModule
            {
                public sealed class Probe
                {
                    public Probe() : this(1) { }
                    public Probe(int value) : this() { }
                }
            }
            """,
            TestMetadataReferences.PreviewParseOptions,
            path: "CircularConstructorChain.cs");
        var compilation = CSharpCompilation.Create(
            "CircularConstructorChain",
            [tree],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.IsTrue(errors.Any(static diagnostic => diagnostic.Id == "CS0768"));
        var module = compilation.GetTypeByMetadataName("TestModule")!;
        var converter = new AstConverter(module, compilation.GetSemanticModel(tree));

        try
        {
            await converter.Convert();
            Assert.Fail("A circular constructor initializer must fail during conversion.");
        }
        catch (SyntaxNodeTransformationException exception)
        {
            Assert.AreEqual(SyntaxKind.ThisConstructorInitializer, exception.Kind);
            Assert.AreSame(tree, exception.SourceLocation.SourceTree);
        }
        catch (OperationTransformationException exception)
        {
            StringAssert.Contains(exception.Message, "circular this(...) chain", StringComparison.Ordinal);
            Assert.AreSame(tree, exception.SourceLocation.SourceTree);
        }
    }

    [TestMethod]
    public async Task ConvertModule_InConstructorOverload_TemporaryUsesBoundSelectorForNewAndBase()
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static Probe Run(int value) => new Probe(value + 1);
                public class Probe
                {
                    public int Value;
                    public Probe(string value) => Value = -1;
                    public Probe(in int value) => Value = value;
                }
                public sealed class Derived : Probe
                {
                    public Derived() : base(7) { }
                }
            }
            """,
            "ast-converter.in-constructor-overload");
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(module);
        var probe = fixture.Module.GetTypeMembers("Probe").Single();
        var constructor = probe.InstanceConstructors.Single(static candidate =>
            candidate.Parameters[0].RefKind == RefKind.In);
        var selector = Util.GetMemberConstructorHelperName(constructor);
        var script = module.ToKnRECMAScript();

        StringAssert.Contains(script, $"new Probe(\"{selector}\", {{ value: value + 1 | 0 }})", StringComparison.Ordinal);
        StringAssert.Contains(script, $"super(\"{selector}\", {{ value: 7 }})", StringComparison.Ordinal);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    [DataRow("in Alias()")]
    [DataRow("Alias()")]
    public async Task ConvertModule_InConstructorOverload_UnsupportedStorageArgumentHasSourceDiagnostic(string argument)
    {
        var fixture = CompileModule(
            $$"""
            public static class TestModule
            {
                public static Probe Run() => new Probe({{argument}});
                private static int[] Values = [1];
                private static ref int Alias() => ref Values[0];
                public class Probe
                {
                    public Probe() { }
                    public Probe(in int value) { }
                }
            }
            """,
            "ast-converter.in-constructor-overload-storage");
        var exception = await Assert.ThrowsExactlyAsync<OperationTransformationException>(
            new AstConverter(fixture.Module, fixture.SemanticModel).Convert);

        StringAssert.Contains(exception.Message, "requires a supported live location", StringComparison.Ordinal);
        Assert.AreEqual(argument, exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_RefOutConstructorOverload_PreservesAliasWriteTimingAndInstance()
    {
        var fixture = CompileModule(
            """
            using System;
            public static class TestModule
            {
                public static int Run(int input)
                {
                    var shared = input;
                    var first = new Probe(ref shared, in shared);
                    var second = new Probe(out var captured);
                    var derived = new Derived(shared);
                    var singleRef = new SingleRefDerived(ref shared);
                    var singleOut = new SingleOutDerived(out var singleOutValue);
                    var array = new[] { 8 };
                    var index = 0;
                    var arrayProbe = new Probe(ref array[index++], in array[0]);
                    var fieldProbe = new Probe(ref first.Value, in first.Value);
                    try
                    {
                        _ = new Probe(ref shared, true);
                    }
                    catch (Exception) { }
                    return first.Value * 10000000 + shared * 100000 + captured * 10000 + second.Value * 1000
                        + derived.Value * 100 + singleRef.Value * 10 + singleOutValue + singleOut.Value
                        + arrayProbe.Value + array[0] + fieldProbe.Value + index;
                }

                public class Probe
                {
                    public int Value;
                    public Probe() { }
                    public Probe(ref int first, in int alias)
                    {
                        first += 2;
                        Value = alias;
                    }
                    public Probe(out int value)
                    {
                        value = 3;
                        Value = 4;
                    }
                    public Probe(ref int value, bool fail)
                    {
                        value += 2;
                        if (fail)
                            throw new Exception();
                    }
                }

                public class SingleRefBase
                {
                    public int Value;
                    public SingleRefBase(ref int first, ref int alias)
                    {
                        first += 2;
                        Value = alias;
                    }
                }

                public sealed class SingleRefDerived : SingleRefBase
                {
                    public SingleRefDerived(ref int value) : base(ref value, ref value) { Value += value; }
                }

                public class SingleOutBase
                {
                    public int Value;
                    public SingleOutBase(out int value) { value = 2; Value = 1; }
                }

                public sealed class SingleOutDerived : SingleOutBase
                {
                    public SingleOutDerived(out int value) : base(out value) { value += 2; }
                }

                public sealed class Derived : Probe
                {
                    public Derived(int value) : base(ref value, in value) { Value += value; }
                }
            }
            """,
            "ast-converter.ref-out-overload-live-location");
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-overload-ref-out-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), script);
            var testPath = Path.Combine(root, "constructor-reference.test.mjs");
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Run } from "./module.mjs";

                globalThis.__jazorTest("constructor references reflect writes immediately", () => {
                  const result = Run(2);
                  if (result !== 60835352)
                    throw new Error(`constructor reference result: ${result}`);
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

    [TestMethod]
    public async Task ConvertModule_CrossModuleReferenceConstructors_UsesProducerSelectorAndSharesLocation()
    {
        var fixture = CompileModule(
            """
            using ECMAScript;

            [ECMAScriptModule("producer.mjs")]
            public static class Producer
            {
                public sealed class Probe
                {
                    public int Value;
                    public Probe() { }
                    public Probe(ref int value, in int alias)
                    {
                        value += 3;
                        Value = alias;
                    }
                    public Probe(out int value, in int alias, int digit)
                    {
                        value = digit;
                        Value = alias;
                    }
                }
            }

            [ECMAScriptModule("consumer.mjs")]
            public static class TestModule
            {
                public static int Run(int value)
                {
                    var item = new Producer.Probe(ref value, in value);
                    var values = new[] { value };
                    var next = 0;
                    var written = new Producer.Probe(out values[next++], in values[0], next + 6);
                    return item.Value * 10000 + value * 1000 + written.Value * 100
                        + values[0] * 10 + next;
                }
            }
            """,
            "ast-converter.cross-module-constructor-reference");
        var producer = fixture.SemanticModel.Compilation.GetTypeByMetadataName("Producer")!;
        var producerModule = await new AstConverter(producer, fixture.SemanticModel).Convert();
        var consumerModule = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(producerModule);
        Assert.IsNotNull(consumerModule);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-cross-module-constructor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "producer.mjs"), producerModule.ToKnRECMAScript());
            await File.WriteAllTextAsync(Path.Combine(root, "consumer.mjs"), consumerModule.ToKnRECMAScript());
            var testPath = Path.Combine(root, "cross-module-constructor.test.mjs");
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Run } from "./consumer.mjs";

                globalThis.__jazorTest("cross-module constructors share the selected argument location", () => {
                  const result = Run(2);
                  if (result !== 55771)
                    throw new Error(`cross-module constructor result: ${result}`);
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

    [TestMethod]
    public async Task ConvertModule_ConstructorReferenceAddress_FailsBeforeLaterArgumentsAndBody()
    {
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                private static int trace;
                private static int Next(int digit)
                {
                    trace = trace * 10 + digit;
                    return digit;
                }

                public static int Run(int mode)
                {
                    trace = 0;
                    Holder? holder = null;
                    int[]? values = mode == 1 ? null : new int[1];
                    try
                    {
                        if (mode == 0)
                            _ = new Probe(out holder!.Value, Next(2));
                        else
                            _ = new Probe(out values![Next(1)], Next(2));
                    }
                    catch (Exception)
                    {
                        trace = trace * 10 + 4;
                    }

                    return trace;
                }

                public static int Readonly(int value)
                {
                    trace = 0;
                    var holder = new Holder(value);
                    var probe = new Probe(in holder.ReadonlyValue, holder.Property, true);
                    return trace * 100 + probe.Value;
                }

                public sealed class Holder
                {
                    public Holder() { }
                    public Holder(int value) { ReadonlyValue = value; }
                    public int Value;
                    public readonly int ReadonlyValue;
                    public int Property => Next(5);
                }

                public sealed class Probe
                {
                    public int Value;
                    public Probe() { }
                    public Probe(out int value, int later)
                    {
                        Next(3);
                        value = later;
                    }
                    public Probe(in int value, in int property, bool marker)
                    {
                        Next(6);
                        Value = value + property;
                    }
                }
            }
            """,
            "ast-converter.constructor-reference-address");
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(module);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-constructor-address-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module.ToKnRECMAScript());
            var testPath = Path.Combine(root, "constructor-address.test.mjs");
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Run, Readonly } from "./module.mjs";

                globalThis.__jazorTest("constructor reference addresses validate before later arguments", () => {
                  const actual = [Run(0), Run(1), Run(2), Readonly(2)];
                  const expected = [4, 14, 14, 5607];
                  if (String(actual) !== String(expected))
                    throw new Error(`expected ${expected}, got ${actual}`);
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

    private static ConstructorFixture CompileModule(string source, string scenarioId)
    {
        var sourceTree = CSharpSyntaxTree.ParseText(
            source,
            TestMetadataReferences.PreviewParseOptions,
            path: "AstConverterConstructorRefOutScenario.cs");
        var compilation = CSharpCompilation.Create(
            "AstConverterConstructorRefOutScenarios_" + Guid.NewGuid().ToString("N"),
            [sourceTree],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.HasCount(
            0,
            errors,
            scenarioId + ":" + Environment.NewLine +
            string.Join(Environment.NewLine, errors.Select(static error => error.ToString())));

        var module = sourceTree.GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Where(static declaration => declaration.Identifier.ValueText == "TestModule")
            .Select(declaration => compilation.GetSemanticModel(sourceTree).GetDeclaredSymbol(declaration))
            .OfType<INamedTypeSymbol>()
            .Single();
        return new ConstructorFixture(module, compilation.GetSemanticModel(sourceTree));
    }

    private sealed record ConstructorFixture(INamedTypeSymbol Module, SemanticModel SemanticModel);
}
