using Jazor.NodeHost;
using Acornima;
using Acornima.Ast;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class AstConverterRuntimeClassScenarioTests
{
    [TestMethod]
    public async Task ConvertModule_IntegralShifts_PreserveWidthSignAndCompoundWriteback()
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static uint UnsignedRight(uint x, int count) => x >> count;
                public static uint UnsignedLeft(uint x, int count) => x << count;
                public static long SignedWideRight(long x, int count) => x >> count;
                public static long LogicalWideRight(long x, int count) => x >>> count;
                public static ulong UnsignedWideLeft(ulong x, int count) => x << count;
                public static byte SmallCompound(byte x, int count) => checked(x <<= count);
                public static uint IndexedCompound()
                {
                    uint[] values = [0x80000000u];
                    int index = 0;
                    values[index++] >>= 1;
                    return values[0] + (uint)index;
                }
            }
            """,
            "integral-shifts");

        var root = RepositoryTemp.CreateDirectory("jazor-integral-shifts-");
        try
        {
            var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
            Assert.IsNotNull(module);
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module.ToKnRECMAScript());
            var test = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(test, """
                import assert from 'node:assert/strict';
                import * as m from './module.mjs';
                assert.equal(m.UnsignedRight(0x80000000, 33), 0x40000000);
                assert.equal(m.UnsignedLeft(1, -1), 0x80000000);
                assert.equal(m.SignedWideRight(-4n, 65), -2n);
                assert.equal(m.LogicalWideRight(-1n, 1), 0x7fffffffffffffffn);
                assert.equal(m.LogicalWideRight(-1n, 64), -1n);
                assert.equal(m.UnsignedWideLeft(3n, -1), 0x8000000000000000n);
                assert.equal(m.SmallCompound(128, 1), 0);
                assert.equal(m.IndexedCompound(), 0x40000001);
                """);
            await NodeModuleRunner.RunAsync(root, test);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_StaticConstructors_InitializeOnDemandAndCacheFailure()
    {
        var fixture = CompileModule(
            """
            using System;
            public static class TestModule
            {
                private static int trace;
                static TestModule() { trace = 1; }
                public static int ReadTrace() => trace;
                public static void ResetTrace() => trace = 0;
                private static int Mark(int value) => trace = trace * 10 + value;
                public static int Read() => First.Value;
                public static int ReadOther() => Second.Value;
                public static int ReadFailed() => Failed.Value;
                public static int Create() => new Instance().Read();
                public static int ReadDerived() => Derived.Own();
                public static int ReadInherited() => Derived.Inherited();
                public static void Construct() => _ = new Derived();
                public class First
                {
                    public static int Value = Mark(2);
                    static First() { Value = Second.Value + 1; }
                }
                public class Second
                {
                    public static int Value { get; set; }
                    static Second() { Value = First.Value + 1; Mark(3); }
                }
                public class Failed
                {
                    public static int Value = Mark(4);
                    static Failed() { throw null!; }
                }
                public class Instance
                {
                    private readonly int initialTrace = Mark(6);
                    static Instance() => Mark(5);
                    public int Read() => initialTrace;
                }
                public class Base
                {
                    static Base() => Mark(8);
                    public Base() => Mark(9);
                    protected static int Value { get; set; } = 4;
                    public static int Inherited() => Value;
                }
                public class Derived : Base
                {
                    static Derived() => Mark(7);
                    public Derived() => Mark(0);
                    public static int Own() => 3;
                }
            }
            """,
            "ast-converter-runtime-class.explicit-static-initialization");
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();

        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        _ = new Parser().ParseModule(script);
        var root = Path.Combine(RepositoryTemp.Root, "jazor-explicit-static-initialization-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), script);
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath,
                """
                import { ReadTrace, Read, ReadOther, ReadFailed, Create, ReadDerived, ReadInherited, Construct, ResetTrace } from "./module.mjs";
                globalThis.__jazorTest("explicit static constructor initialization", () => {
                    if (ReadTrace() !== 1 || Read() !== 14 || ReadOther() !== 13 || Read() !== 14 || ReadTrace() !== 123)
                        throw new Error("first use and reentrant initialization order");
                    const errors = [];
                    for (let attempt = 0; attempt < 2; attempt++) {
                        try { ReadFailed(); } catch (error) { errors.push(error); }
                    }
                    if (errors.length !== 2 || errors[0] !== null || errors[1] !== null || ReadTrace() !== 1234)
                        throw new Error("failed initializer executed twice or changed exception");
                    if (Create() !== 123456 || ReadTrace() !== 123456 || Create() !== 1234566)
                        throw new Error("type initialization must precede instance field effects and run once");
                    ResetTrace();
                    if (ReadDerived() !== 3 || ReadTrace() !== 7)
                        throw new Error("derived static method must initialize the derived type alone");
                    if (ReadInherited() !== 4 || ReadTrace() !== 78)
                        throw new Error("inherited static method must initialize its declaring type");
                    Construct();
                    if (ReadTrace() !== 7890)
                        throw new Error("construction must run base and derived bodies in order");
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
    public async Task ConvertModule_BaseFieldAndDerivedPropertyWithSameKey_ReportsDerivedProperty()
    {
        var fixture = CompileModule("""
            public static class TestModule
            {
                public class Parent { public int Value = 1; }
                public class Child : Parent { public new int Value => base.Value + 1; }
            }
            """, "ast-converter-runtime-class.base-field-property-collision");
        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(
            () => new AstConverter(fixture.Module, fixture.SemanticModel).Convert());

        Assert.Contains("would be shadowed by inherited field", error.Message);
        Assert.AreEqual("Value", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
        Assert.Contains("public new int Value", error.SourceLocation.SourceTree.GetText().Lines.GetLineFromPosition(error.SourceLocation.SourceSpan.Start).ToString());
    }

    [TestMethod]
    public async Task ConvertModule_BaseFields_KeepHiddenSlotsSeparateAcrossUpdatesAndRefCalls()
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public class Parent
                {
                    public int Value = 1;
                    protected int Revision = 2;
                    private int Secret = 3;
                    public int Read() => Value * 100 + Revision * 10 + Secret;
                }
                public class Child : Parent
                {
                    public new int Value = 9;
                    public int Change()
                    {
                        base.Value += 4;
                        base.Revision++;
                        Increment(ref base.Value);
                        (base.Revision, Value) = (7, 8);
                        return Read() * 10 + Value;
                    }
                }
                private static void Increment(ref int value) { value++; }
                public static int Run()
                {
                    int calls = 0;
                    Child child = new();
                    Child Get() { calls++; return child; }
                    Get().Value++;
                    return Get().Change() * 10 + calls;
                }
            }
            """,
            "ast-converter-runtime-class.bound-base-fields");
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();

        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        _ = new Parser().ParseModule(script);
        var root = Path.Combine(RepositoryTemp.Root, "jazor-bound-base-fields-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), script);
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath,
                """
                import { Run } from "./module.mjs";
                globalThis.__jazorTest("base field symbol storage", () => {
                    const result = Run();
                    if (result !== 67382)
                        throw new Error("unexpected base field result: " + result);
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
    public async Task ConvertModule_NestedClasses_KeepCollidingTypesAndStaticHelperStateSeparate()
    {
        const string scenarioId = "ast-converter-runtime-class.nested-classes";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static int Initial = Run();
                public static int Run() => new Left<int>.Inner(3).Read() + new Right.Inner().Read() + Helper.Read<int>();
                public class Left<T>
                {
                    public class Inner
                    {
                        public int Value;
                        public Inner(int value) { Value = value; }
                        public int Read() => Value;
                    }
                }
                public class Right
                {
                    public class Inner
                    {
                        public int Read() => 20;
                    }
                }
                public static class Helper
                {
                    public static int State = 1;
                    public static int Read<T>() => State++;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();

        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        _ = new Parser().ParseModule(script);
        Assert.AreEqual(3, module.Body.OfType<ClassDeclaration>().Count());
        var root = Path.Combine(RepositoryTemp.Root, "jazor-nested-classes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), script);
            var testPath = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(testPath,
                """
                import { Initial, Run } from "./module.mjs";
                globalThis.__jazorTest("nested class bindings and initialization", () => {
                    if (Initial !== 24 || Run() !== 25 || Run() !== 26)
                        throw new Error(`unexpected nested class results, initial=${Initial}`);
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
    public async Task ConvertModule_NullForgivingFieldInitializer_LowersUnderlyingDefaultValue()
    {
        const string scenarioId = "ast-converter-module.null-forgiving-field-initializer";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static string RequiredName = default!;
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "RequiredName = null", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("default", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public void ConvertRuntimeClass_NullForgivingAutoPropertyInitializer_LowersUnderlyingDefaultValue()
    {
        const string scenarioId = "ast-converter-runtime-class.null-forgiving-auto-property-initializer";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class ViewModel
                {
                    public string RequiredName { get; set; } = default!;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var declaration = converter.ConvertRuntimeClass(fixture.GetType("ViewModel"));
        var script = declaration.ToKnRECMAScript();

        StringAssert.Contains(script, "class ViewModel", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "= null", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("default", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseScript(script);
    }

    [TestMethod]
    public void ConvertRuntimeClass_AutoPropertyHostRewritesBothAccessorsAndPreservesUnclaimedReceiver()
    {
        const string scenarioId = "ast-converter-runtime-class.auto-property-host-receiver";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Widget
                {
                    public int Reactive { get; set; }
                    public int Plain { get; set; }
                }
            }
            """,
            scenarioId);
        var type = fixture.GetType("Widget");
        var reactiveField = type.GetMembers("<Reactive>k__BackingField").OfType<IFieldSymbol>().Single();
        var plainField = type.GetMembers("<Plain>k__BackingField").OfType<IFieldSymbol>().Single();
        var options = new AstConverterOptions(
            AstConverterProfile.Standard,
            Host: new CompositeSemanticWalkerHost(new PassiveStorageHost(), new ReactiveStorageHost()),
            RuntimeClassPrivateStorage: RuntimeClassPrivateStorage.ProxySafeMangledProperties);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel, options);

        var script = converter.ConvertRuntimeClass(type).ToKnRECMAScript();
        var reactiveKey = RuntimeClassPrivateStorageNames.GetProxySafeFieldName(reactiveField);
        var plainKey = RuntimeClassPrivateStorageNames.GetProxySafeFieldName(plainField);

        StringAssert.Contains(script, $"return reactiveState.{reactiveKey};", StringComparison.Ordinal);
        StringAssert.Contains(script, $"reactiveState.{reactiveKey} = value;", StringComparison.Ordinal);
        StringAssert.Contains(script, $"return this.{plainKey};", StringComparison.Ordinal);
        StringAssert.Contains(script, $"this.{plainKey} = value;", StringComparison.Ordinal);
        _ = new Parser().ParseScript(script);
    }

    [TestMethod]
    public void ConvertRuntimeClass_DuplicateJavaScriptMemberName_RejectsTheUnsafeShape()
    {
        const string scenarioId = "ast-converter-runtime-class.duplicate-javascript-member-name";
        var fixture = CompileModule(
            """
            using ECMAScript;

            public static class TestModule
            {
                public sealed class Widget
                {
                    public int Value;

                    [ECMAScriptName("Value")]
                    public int Read() => Value;
                }
            }
            """,
            scenarioId,
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var exception = Assert.ThrowsExactly<NotSupportedException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);

        StringAssert.Contains(exception.Message, "duplicate JavaScript member name", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, "Value", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, "Read", StringComparison.Ordinal, scenarioId);
    }

    [TestMethod]
    public void ConvertRuntimeClass_ProxySafeAutoPropertyStorageCollision_RejectsAliasedMember()
    {
        const string scenarioId = "ast-converter-runtime-class.proxy-safe-auto-property-storage-collision";
        var nameFixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Widget
                {
                    public int Value { get; set; }
                    public int Read() => Value;
                }
            }
            """,
            scenarioId + ".name");
        var property = nameFixture.GetType("Widget")
            .GetMembers("Value")
            .OfType<IPropertySymbol>()
            .Single();
        var storageName = "$jazor$private$" + Jazor.Common.Format.HashName(
            property.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat));
        var fixture = CompileModule(
            $$"""
            using ECMAScript;

            public static class TestModule
            {
                public sealed class Widget
                {
                    public int Value { get; set; }

                    [ECMAScriptName("{{storageName}}")]
                    public int Read() => Value;
                }
            }
            """,
            scenarioId,
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var options = new AstConverterOptions(
            AstConverterProfile.Standard,
            RuntimeClassPrivateStorage: RuntimeClassPrivateStorage.ProxySafeMangledProperties);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel, options);

        var exception = Assert.ThrowsExactly<NotSupportedException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);

        StringAssert.Contains(exception.Message, "duplicate JavaScript member name", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, storageName, StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, "Read", StringComparison.Ordinal, scenarioId);
    }

    [TestMethod]
    public void ConvertRuntimeClass_ProxySafePrimaryConstructorStorageCollision_RejectsAliasedMember()
    {
        const string scenarioId = "ast-converter-runtime-class.proxy-safe-primary-constructor-storage-collision";
        var nameFixture = CompileModule(
            """
            using ECMAScript;

            public static class TestModule
            {
                public sealed class Widget(int value)
                {
                    [ECMAScriptName("placeholder")]
                    public int Read() => value;
                }
            }
            """,
            scenarioId + ".name",
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var parameter = nameFixture.GetType("Widget")
            .InstanceConstructors
            .Single(static constructor => !constructor.IsImplicitlyDeclared)
            .Parameters
            .Single();
        var storageName = "$jazor$private$$jazorPrimary_" +
            Jazor.Common.Format.HashName(
                parameter.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)).TrimStart('_');
        var fixture = CompileModule(
            $$"""
            using ECMAScript;

            public static class TestModule
            {
                public sealed class Widget(int value)
                {
                    [ECMAScriptName("{{storageName}}")]
                    public int Read() => value;
                }
            }
            """,
            scenarioId,
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var options = new AstConverterOptions(
            AstConverterProfile.Standard,
            RuntimeClassPrivateStorage: RuntimeClassPrivateStorage.ProxySafeMangledProperties);

        var exception = Assert.ThrowsExactly<SymbolTransformationException>(
            () => new AstConverter(fixture.Module, fixture.SemanticModel, options)
                .ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);

        StringAssert.Contains(exception.Message, "duplicate JavaScript member name", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, storageName, StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, "Read", StringComparison.Ordinal, scenarioId);
        Assert.AreEqual("Read", exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public void ConvertRuntimeClass_ProxySafeEventStorageCollision_RejectsAliasedMember()
    {
        const string scenarioId = "ast-converter-runtime-class.proxy-safe-event-storage-collision";
        var nameFixture = CompileModule(
            """
            using System;
            using ECMAScript;

            public static class TestModule
            {
                public sealed class Widget
                {
                    public event Action? Changed;

                    [ECMAScriptName("placeholder")]
                    public void Read()
                    {
                    }
                }
            }
            """,
            scenarioId + ".name",
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var eventSymbol = nameFixture.GetType("Widget")
            .GetMembers("Changed")
            .OfType<IEventSymbol>()
            .Single();
        var storageName = "$jazor$private$" + EventLowering.GetStorageName(eventSymbol);
        var fixture = CompileModule(
            $$"""
            using System;
            using ECMAScript;

            public static class TestModule
            {
                public sealed class Widget
                {
                    public event Action? Changed;

                    [ECMAScriptName("{{storageName}}")]
                    public void Read()
                    {
                    }
                }
            }
            """,
            scenarioId,
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var options = new AstConverterOptions(
            AstConverterProfile.Standard,
            RuntimeClassPrivateStorage: RuntimeClassPrivateStorage.ProxySafeMangledProperties);

        var exception = Assert.ThrowsExactly<NotSupportedException>(
            () => new AstConverter(fixture.Module, fixture.SemanticModel, options)
                .ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);

        StringAssert.Contains(exception.Message, "duplicate JavaScript member name", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, storageName, StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, "Read", StringComparison.Ordinal, scenarioId);
    }

    [TestMethod]
    public async Task ConvertModule_IteratorMethods_DeclareSyncAndAsyncGeneratorArtifacts()
    {
        const string scenarioId = "ast-converter.iterator-method-generator-artifact";
        var fixture = CompileModule(
            """
            using System.Collections.Generic;

            public static class TestModule
            {
                public static IEnumerable<int> ModuleValues(int start)
                {
                    yield return start;
                    yield return start + 1;
                }

                public static async IAsyncEnumerable<int> AsyncModuleValues(int start)
                {
                    yield return start;
                    yield return start + 1;
                }

                public static int DoesNotLeakNestedIterator()
                {
                    IEnumerable<int> Nested()
                    {
                        yield return 1;
                    }

                    return 7;
                }

                public sealed class Stream
                {
                    public IEnumerable<int> Values(int start)
                    {
                        yield return start;
                        yield return start + 1;
                    }

                    public async IAsyncEnumerable<int> AsyncValues(int start)
                    {
                        yield return start;
                        yield return start + 1;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "function* ModuleValues(start)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "async function* AsyncModuleValues(start)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "function DoesNotLeakNestedIterator()", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("function* doesNotLeakNestedIterator()", StringComparison.Ordinal), scenarioId);
        StringAssert.Contains(script, "*Values(start)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "async *AsyncValues(start)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-iterator-artifact-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "iterators.mjs");
            var testPath = Path.Combine(root, "iterators.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import {
                  Stream,
                  AsyncModuleValues,
                  DoesNotLeakNestedIterator,
                  ModuleValues
                } from "./iterators.mjs";

                async function collectAsync(Values) {
                  const result = [];
                  for await (const value of Values)
                    result.push(value);
                  return result;
                }

                globalThis.__jazorTest("generated iterator methods retain JavaScript generator protocols", async () => {
                  const stream = new Stream();
                  const syncValues = Array.from(ModuleValues(3));
                  const memberValues = Array.from(stream.Values(5));
                  const AsyncValues = await collectAsync(AsyncModuleValues(7));
                  const asyncMemberValues = await collectAsync(stream.AsyncValues(9));

                  if (syncValues.join(",") !== "3,4" || memberValues.join(",") !== "5,6")
                    throw new Error("synchronous iterator result did not preserve yield order");
                  if (AsyncValues.join(",") !== "7,8" || asyncMemberValues.join(",") !== "9,10")
                    throw new Error("asynchronous iterator result did not preserve yield order");
                  if (DoesNotLeakNestedIterator() !== 7)
                    throw new Error("nested iterator incorrectly changed its containing method into a generator");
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
    public async Task ConvertRuntimeClass_FieldBackedProperty_DeclaresParseablePrivateStorage()
    {
        const string scenarioId = "ast-converter-runtime-class.field-backed-property-private-storage";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Counter
                {
                    public int Value
                    {
                        get;
                        set => field = value;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var declaration = converter.ConvertRuntimeClass(fixture.GetType("Counter"));
        var script = declaration.ToKnRECMAScript();

        StringAssert.Contains(script, "get Value()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "set Value(value)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "this.#", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseScript(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-field-property-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "counter.mjs");
            var testPath = Path.Combine(root, "counter.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                "export " + script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Counter } from "./counter.mjs";

                globalThis.__jazorTest("field-backed accessor stores and reads its assigned value", () => {
                  const counter = new Counter();
                  counter.Value = 42;
                  if (counter.Value !== 42)
                    throw new Error("field-backed property did not preserve the assigned value");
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
    public async Task ConvertModule_PrimaryConstructorCapturedParameters_UseClrDefaultsAndRetainValues()
    {
        const string scenarioId = "ast-converter-runtime-class.primary-constructor-captured-parameter-defaults";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Snapshot(long total, string label)
                {
                    public long Total() => total;

                    public string Label() => label;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "class Snapshot", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "= 0n", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "= null", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-primary-constructor-defaults-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "snapshot.mjs");
            var testPath = Path.Combine(root, "snapshot.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Snapshot } from "./snapshot.mjs";

                globalThis.__jazorTest("primary constructor parameters survive their private storage bridge", () => {
                  const snapshot = new Snapshot(42n, "published");
                  if (snapshot.Total() !== 42n || snapshot.Label() !== "published")
                    throw new Error("primary constructor values were not retained by the generated class");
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
    public async Task ConvertModule_LocalToArrayHelper_IsNotLoweredAsEnumerableIntrinsic()
    {
        const string scenarioId = "ast-converter-runtime-class.local-to-array-helper";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static int ToArray(int value) => value + 1;

                public static int Project() => ToArray(41);
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "return ToArray(41)", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("Array.from", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-local-to-array-helper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "helpers.mjs");
            var testPath = Path.Combine(root, "helpers.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Project } from "./helpers.mjs";

                globalThis.__jazorTest("a source helper named ToArray remains a source helper", () => {
                  if (Project() !== 42)
                    throw new Error(`expected the local ToArray helper result 42, got ${Project()}`);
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
    public void ConvertRuntimeClass_ModuleDeclaredBase_UsesExtendsAndSynthesizesSuper()
    {
        const string scenarioId = "ast-converter-runtime-class.module-base-implicit-super";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public class Base
                {
                    public Base()
                    {
                    }
                }

                public sealed class Derived : Base
                {
                }
            }
            """,
            scenarioId);
        var derived = fixture.GetType("Derived");
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var declaration = converter.ConvertRuntimeClass(derived);
        var script = declaration.ToKnRECMAScript();

        Assert.AreEqual("Derived", declaration.Id?.Name, scenarioId);
        StringAssert.Contains(script, "class Derived extends Base", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "super()", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseScript(script);
    }

    [TestMethod]
    public void ConvertRuntimeClass_OverloadedModuleBase_PassesConstructorHelperSelector()
    {
        const string scenarioId = "ast-converter-runtime-class.overloaded-module-base";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public class Base
                {
                    public Base()
                    {
                    }

                    public Base(int mode)
                    {
                    }
                }

                public sealed class Derived : Base
                {
                }
            }
            """,
            scenarioId);
        var baseDefaultConstructor = fixture.GetType("Base").InstanceConstructors
            .Single(static constructor => !constructor.IsImplicitlyDeclared && constructor.Parameters.Length == 0);
        var derived = fixture.GetType("Derived");
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var declaration = converter.ConvertRuntimeClass(derived);
        var script = declaration.ToKnRECMAScript();
        var expectedHelper = Util.GetMemberConstructorHelperName(baseDefaultConstructor);

        Assert.AreEqual("Derived", declaration.Id?.Name, scenarioId);
        StringAssert.Contains(script, "class Derived extends Base", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, $"super(\"{expectedHelper}\")", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseScript(script);
    }

    [TestMethod]
    public async Task ConvertModule_ExplicitBaseInitializerWithOverloadedBase_PreservesBoundSelectorAndArguments()
    {
        const string scenarioId = "ast-converter-runtime-class.explicit-base-initializer-overloaded-base";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public class Base
                {
                    public int Value;

                    public Base(int seed)
                    {
                        Value = seed;
                    }

                    public Base(string label)
                    {
                        Value = 100;
                    }
                }

                public sealed class Derived : Base
                {
                    public Derived(int seed) : base(seed + 1)
                    {
                        Value += 10;
                    }
                }
            }
            """,
            scenarioId);
        var baseIntConstructor = fixture.GetType("Base").InstanceConstructors
            .Single(static constructor =>
                !constructor.IsImplicitlyDeclared &&
                constructor.Parameters.Length == 1 &&
                constructor.Parameters[0].Type.SpecialType == SpecialType.System_Int32);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();
        var expectedHelper = Util.GetMemberConstructorHelperName(baseIntConstructor);

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, $"super(\"{expectedHelper}\", seed + 1 | 0)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-explicit-base-initializer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "classes.mjs");
            var testPath = Path.Combine(root, "classes.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Derived } from "./classes.mjs";

                globalThis.__jazorTest("explicit base initializer selects the Roslyn-bound overload", () => {
                  const derived = new Derived(4);
                  if (derived.Value !== 15)
                    throw new Error(`expected the int base constructor and derived body to produce 15, got ${derived.Value}`);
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
    public async Task ConvertModule_CompoundFromEndArrayMutation_EvaluatesMethodReceiverOnce()
    {
        const string scenarioId = "ast-converter-runtime-class.compound-from-end-array-mutation";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Measurement
                {
                    public int[] Values = [3, 4];
                    public int Reads;

                    public int[] GetValues()
                    {
                        Reads++;
                        return Values;
                    }

                    public int IncreaseLast(int amount)
                    {
                        GetValues()[^1] += amount;
                        return Reads * 100 + Values[^1];
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "GetValues()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, ".length - 1", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-compound-array-mutation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "measurement.mjs");
            var testPath = Path.Combine(root, "measurement.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Measurement } from "./measurement.mjs";

                globalThis.__jazorTest("compound from-end array mutation evaluates the receiver once", () => {
                  const measurement = new Measurement();
                  const result = measurement.IncreaseLast(5);
                  if (result !== 109 || measurement.Reads !== 1 || measurement.Values[1] !== 9)
                    throw new Error(`expected one receiver call and [3, 9], got result=${result}, reads=${measurement.Reads}, values=${measurement.Values}`);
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
    public async Task ConvertModule_UsingDeclaration_DisposesResourcesInReverseOrderOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.using-declaration-reverse-disposal";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Resource : IDisposable
                {
                    private readonly Recorder owner;
                    private readonly string label;

                    public Resource(Recorder owner, string label)
                    {
                        this.owner = owner;
                        this.label = label;
                    }

                    public void Dispose()
                    {
                        owner.Append(label);
                    }
                }

                public sealed class Recorder
                {
                    private string trace = "";

                    public string Trace => trace;

                    public void Append(string part)
                    {
                        trace += part;
                    }

                    public void Run()
                    {
                        using var first = new Resource(this, "first:");
                        using var second = new Resource(this, "second:");
                        Append("body:");
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "try", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "finally", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-using-declaration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "using-declaration.mjs");
            var testPath = Path.Combine(root, "using-declaration.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Recorder } from "./using-declaration.mjs";

                globalThis.__jazorTest("using declarations release resources in reverse acquisition order", () => {
                  const recorder = new Recorder();
                  recorder.Run();
                  if (recorder.Trace !== "body:second:first:")
                    throw new Error(`expected body then reverse disposal, got ${recorder.Trace}`);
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
    public async Task ConvertModule_AwaitUsingDeclaration_AwaitsReverseDisposalOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.await-using-declaration-reverse-disposal";
        var fixture = CompileModule(
            """
            using System;
            using System.Threading.Tasks;

            public static class TestModule
            {
                public sealed class Resource : IAsyncDisposable
                {
                    private readonly Recorder owner;
                    private readonly string label;

                    public Resource(Recorder owner, string label)
                    {
                        this.owner = owner;
                        this.label = label;
                    }

                    public async ValueTask DisposeAsync()
                    {
                        owner.Append(label + "start:");
                        await Task.Yield();
                        owner.Append(label + "done:");
                    }
                }

                public sealed class Recorder
                {
                    private string trace = "";

                    public string Trace => trace;

                    public void Append(string part)
                    {
                        trace += part;
                    }

                    public async Task RunAsync()
                    {
                        await using var first = new Resource(this, "first:");
                        await using var second = new Resource(this, "second:");
                        Append("body:");
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "await second.DisposeAsync()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "await first.DisposeAsync()", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-await-using-declaration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "await-using-declaration.mjs");
            var testPath = Path.Combine(root, "await-using-declaration.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Recorder } from "./await-using-declaration.mjs";

                globalThis.__jazorTest("await using waits for reverse-order asynchronous disposal", async () => {
                  const recorder = new Recorder();
                  const run = recorder.RunAsync();
                  if (recorder.Trace !== "body:second:start:")
                    throw new Error(`expected the second disposer to suspend RunAsync, got ${recorder.Trace}`);

                  await run;
                  if (recorder.Trace !== "body:second:start:second:done:first:start:first:done:")
                    throw new Error(`expected awaited reverse disposal, got ${recorder.Trace}`);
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
    public async Task ConvertModule_AwaitUsing_ConsumesCompletedValueTaskDefaults()
    {
        const string scenarioId = "await-using-completed-value-task-defaults";
        var fixture = CompileModule(
            """
            using System;
            using System.Threading.Tasks;

            public static class TestModule
            {
                private static int trace;
                public sealed class Resource(bool explicitConstructor) : IAsyncDisposable
                {
                    public ValueTask DisposeAsync()
                    {
                        trace = trace * 10 + (explicitConstructor ? 2 : 1);
                        return explicitConstructor ? new ValueTask() : default;
                    }
                }

                public static ValueTask ExplicitDefault() => default(ValueTask);

                public static async Task<int> Run()
                {
                    await using (var first = new Resource(false))
                    await using (var second = new Resource(true))
                        trace = 3;
                    await ExplicitDefault();
                    return trace;
                }
            }
            """,
            scenarioId);
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(module, scenarioId);

        var root = RepositoryTemp.CreateDirectory("jazor-completed-valuetask-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), module.ToKnRECMAScript());
            var testPath = Path.Combine(root, "runtime.test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import { ExplicitDefault, Run } from "./app.mjs";
                import assert from "node:assert/strict";
                globalThis.__jazorTest("completed ValueTask defaults can be awaited", async () => {
                    const completed = ExplicitDefault();
                    assert.ok(completed instanceof Promise);
                    assert.equal(await completed, undefined);
                    assert.equal(await Run(), 321);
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
    public async Task ConvertModule_UsingExpression_DisposesSingleFactoryResultAcrossReturnAndThrowOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.using-expression-return-throw";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Recorder
                {
                    private string trace = "";
                    private int factoryCalls;

                    public string Trace => trace;
                    public int FactoryCalls => factoryCalls;

                    public string ReturnThroughUsing()
                    {
                        using (Open("return"))
                        {
                            Append("body:return|");
                            return Trace;
                        }
                    }

                    public void ThrowThroughUsing()
                    {
                        using (Open("throw"))
                        {
                            Append("body:throw|");
                            throw null;
                        }
                    }

                    private Resource Open(string label)
                    {
                        factoryCalls++;
                        Append("open:" + label + "|");
                        return new Resource(this, label);
                    }

                    public void Append(string value)
                    {
                        trace += value;
                    }

                }

                public sealed class Resource : IDisposable
                {
                    private readonly Recorder owner;
                    private readonly string label;

                    public Resource(Recorder owner, string label)
                    {
                        this.owner = owner;
                        this.label = label;
                    }

                    public void Dispose()
                    {
                        owner.Append("dispose:" + label + "|");
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "try", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "finally", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-using-expression-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "using-expression.mjs");
            var testPath = Path.Combine(root, "using-expression.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Recorder } from "./using-expression.mjs";

                globalThis.__jazorTest("using expression caches its resource and disposes it across control-flow exits", () => {
                  const returning = new Recorder();
                  const returned = returning.ReturnThroughUsing();
                  if (returned !== "open:return|body:return|" ||
                      returning.Trace !== "open:return|body:return|dispose:return|" ||
                      returning.FactoryCalls !== 1) {
                    throw new Error(`unexpected return trace: returned=${returned}, trace=${returning.Trace}, calls=${returning.FactoryCalls}`);
                  }

                  const throwing = new Recorder();
                  let observedFailure = false;
                  try {
                    throwing.ThrowThroughUsing();
                  } catch {
                    observedFailure = true;
                  }
                  if (!observedFailure ||
                      throwing.Trace !== "open:throw|body:throw|dispose:throw|" ||
                      throwing.FactoryCalls !== 1) {
                    throw new Error(`unexpected throw trace: observed=${observedFailure}, trace=${throwing.Trace}, calls=${throwing.FactoryCalls}`);
                  }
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
    public async Task ConvertModule_ErasedInterfacePattern_UsesNullabilityAndProbesOnce()
    {
        const string scenarioId = "ast-converter-runtime-class.erased-interface-pattern";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Matcher
                {
                    private IComparable? next;
                    private int probes;

                    public int Probes => probes;

                    public void SetNext(IComparable? value)
                    {
                        next = value;
                    }

                    private IComparable? Probe()
                    {
                        probes++;
                        return next;
                    }

                    public bool HasTag()
                    {
                        return Probe() is IComparable;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "!= null", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("instanceof IComparable", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-erased-interface-pattern-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "erased-interface-pattern.mjs");
            var testPath = Path.Combine(root, "erased-interface-pattern.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Matcher } from "./erased-interface-pattern.mjs";

                globalThis.__jazorTest("erased interface pattern keeps C# null semantics and evaluates its source once", () => {
                  const matcher = new Matcher();
                  matcher.SetNext(null);
                  if (matcher.HasTag() || matcher.Probes !== 1)
                    throw new Error(`expected a null result after one probe, got result=${matcher.HasTag()}, probes=${matcher.Probes}`);

                  matcher.SetNext("tag");
                  if (!matcher.HasTag() || matcher.Probes !== 2)
                    throw new Error(`expected a tagged result after two probes, got result=${matcher.HasTag()}, probes=${matcher.Probes}`);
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
    public async Task ConvertModule_ListPatternSwitchExpression_CapturesSliceAndEvaluatesDiscriminantOnce()
    {
        const string scenarioId = "ast-converter-runtime-class.list-pattern-switch-expression";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Matcher
                {
                    private int[]? next;
                    private int probes;

                    public int Probes => probes;

                    public void SetNext(int[]? value)
                    {
                        next = value;
                    }

                    private int[]? Probe()
                    {
                        probes++;
                        return next;
                    }

                    public int Describe()
                    {
                        return Probe() switch
                        {
                            [1, .. var tail] when tail.Length > 0 => tail[0],
                            [1] => 100,
                            null => -1,
                            _ => -2
                        };
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "Array.isArray", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-list-pattern-switch-expression-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "list-pattern-switch-expression.mjs");
            var testPath = Path.Combine(root, "list-pattern-switch-expression.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Matcher } from "./list-pattern-switch-expression.mjs";

                globalThis.__jazorTest("list-pattern switch expression preserves arm ordering and single evaluation", () => {
                  const matcher = new Matcher();
                  const cases = [
                    [[1, 9], 9],
                    [[1], 100],
                    [null, -1],
                    [[2, 9], -2]
                  ];

                  for (const [value, expected] of cases) {
                    matcher.SetNext(value);
                    const result = matcher.Describe();
                    if (result !== expected)
                      throw new Error(`expected ${expected}, got ${result}`);
                  }

                  if (matcher.Probes !== cases.length)
                    throw new Error(`expected ${cases.length} discriminant probes, got ${matcher.Probes}`);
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
    public async Task ConvertModule_StructuralListPattern_UsesCustomLengthIndexerAndSliceContractsOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.structural-list-pattern";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Segment
                {
                    private readonly int[] values;

                    public Segment(int[] values)
                    {
                        this.values = values;
                    }

                    public int Length => values.Length;

                    public int this[int index]
                    {
                        get => values[index];
                        set => values[index] = value;
                    }

                    public Segment Slice(int start, int length)
                    {
                        var slice = new int[length];
                        for (var index = 0; index < length; index++)
                            slice[index] = values[start + index];
                        return new Segment(slice);
                    }
                }

                public sealed class Matcher
                {
                    private int probes;

                    public int Describe(Segment segment)
                    {
                        return segment switch
                        {
                            [1, .. var middle, 9] when middle.Length == 1 => middle[0],
                            [1, 9] => 90,
                            _ => -1
                        };
                    }

                    public int Mutate(Segment segment)
                    {
                        segment[1] = 4;
                        segment[1] += 2;
                        return segment[1];
                    }

                    public int MutateLast(Segment segment)
                    {
                        Read(segment)[^1] += 2;
                        return probes * 100 + segment[^1];
                    }

                    private Segment Read(Segment segment)
                    {
                        probes++;
                        return segment;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();
        var indexer = fixture.GetType("Segment")
            .GetMembers()
            .OfType<IPropertySymbol>()
            .Single(static property => property.IsIndexer);
        var getterHelper = Util.GetMemberIndexerAccessorHelperName(indexer.GetMethod!);
        var setterHelper = Util.GetMemberIndexerAccessorHelperName(indexer.SetMethod!);

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, ".length", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, ".Slice(1, ", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, getterHelper + "(", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, setterHelper + "(", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("get this[]", StringComparison.Ordinal), script);
        Assert.IsFalse(script.Contains("Array.isArray(segment)", StringComparison.Ordinal), script);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-structural-list-pattern-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "structural-list-pattern.mjs");
            var testPath = Path.Combine(root, "structural-list-pattern.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Matcher, Segment } from "./structural-list-pattern.mjs";

                globalThis.__jazorTest("structural list pattern preserves custom collection semantics", () => {
                  const matcher = new Matcher();
                  const cases = [
                    [[1, 5, 9], 5],
                    [[1, 9], 90],
                    [[1, 5, 6, 9], -1],
                    [[2, 5, 9], -1]
                  ];

                  for (const [values, expected] of cases) {
                    const actual = matcher.Describe(new Segment(values));
                    if (actual !== expected)
                      throw new Error(`expected ${expected}, got ${actual} for ${values}`);
                  }

                  const writable = new Segment([1, 2, 3]);
                  const updated = matcher.Mutate(writable);
                  if (updated !== 6)
                    throw new Error(`expected indexer mutation to return 6, got ${updated}`);

                  const lastUpdated = matcher.MutateLast(writable);
                  if (lastUpdated !== 105)
                    throw new Error(`expected one receiver read and a final value of 5, got result=${lastUpdated}`);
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
    public async Task ConvertModule_RangeListPattern_MatchesClrAccessorOrderAndEndpoints()
    {
        const string scenarioId = "ast-converter-runtime-class.range-list-pattern";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Buffer
                {
                    private readonly int[] values;
                    public int Trace;

                    public Buffer(int[] values) => this.values = values;

                    public Buffer Read()
                    {
                        Mark(1);
                        return this;
                    }

                    public int Length
                    {
                        get
                        {
                            Mark(2);
                            return values.Length;
                        }
                    }

                    public int this[Index index]
                    {
                        get
                        {
                            Mark(index.IsFromEnd ? 4 : 3);
                            Mark(index.Value);
                            return values[index];
                        }
                    }

                    public int[] this[Range range]
                    {
                        get
                        {
                            Mark(range.Start.IsFromEnd ? 6 : 5);
                            Mark(range.Start.Value);
                            Mark(range.End.IsFromEnd ? 8 : 7);
                            Mark(range.End.Value);
                            return [42];
                        }
                    }

                    public int[] Slice(int start, int length)
                    {
                        Mark(9);
                        return [99];
                    }

                    private void Mark(int digit) => Trace = Trace * 10 + digit;
                }

                public static int[] Run(int[] values, int shape)
                {
                    var buffer = new Buffer(values);
                    int result;
                    switch (shape)
                    {
                        case 0:
                            result = buffer.Read() is [1, .. var middle, 9] ? middle[0] : -1;
                            break;
                        case 1:
                            result = buffer.Read() is [1, .. var tail] ? tail[0] : -1;
                            break;
                        case 2:
                            result = buffer.Read() is [.. var head, 9] ? head[0] : -1;
                            break;
                        case 3:
                            result = buffer.Read() is [.. var whole] ? whole[0] : -1;
                            break;
                        case 4:
                            result = buffer.Read() is [1, .. [var element], 9] ? element : -1;
                            break;
                        default:
                            result = buffer.Read() is [1, .. _, 9] ? 1 : -1;
                            break;
                    }
                    return [result, buffer.Trace];
                }
            }
            """,
            scenarioId);
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript());
        _ = new Parser().ParseModule(script);

        (int[] Values, int Shape)[] inputs =
        [
            ([1, 7, 9], 0), ([0, 7, 9], 0), ([1, 7, 0], 0), ([1], 0),
            ([1, 7, 9], 1), ([1, 7, 9], 2), ([], 3), ([1, 7, 9], 4), ([1, 7, 9], 5)
        ];
        // Run the exact same pattern source under Roslyn's CLR backend to observe its accessor protocol.
        using var assembly = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(assembly);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        assembly.Position = 0;
        var loadContext = new System.Runtime.Loader.AssemblyLoadContext(scenarioId, isCollectible: true);
        try
        {
            var run = loadContext.LoadFromStream(assembly).GetType("TestModule")!.GetMethod("Run")!;
            var cases = inputs.Select(input => new
            {
                input.Values,
                input.Shape,
                Expected = (int[])run.Invoke(null, [input.Values, input.Shape])!
            }).ToArray();
            var root = RepositoryTemp.CreateDirectory("jazor-range-list-pattern-");
            try
            {
                await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(root);
                await File.WriteAllTextAsync(Path.Combine(root, "scenario.mjs"), script);
                var testPath = Path.Combine(root, "scenario.test.mjs");
                await File.WriteAllTextAsync(testPath, $$"""
                    import assert from "node:assert/strict";
                    import { Run } from "./scenario.mjs";

                    globalThis.__jazorTest("Range list patterns preserve the CLR trace", () => {
                        for (const { Values, Shape, Expected } of {{System.Text.Json.JsonSerializer.Serialize(cases)}}) {
                            assert.deepEqual(Run(Values, Shape), Expected, JSON.stringify({ Values, Shape }));
                        }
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
        finally
        {
            loadContext.Unload();
        }
    }

    [TestMethod]
    public async Task ConvertModule_OverloadedRuntimeClassIndexers_UseDistinctSymbolBoundHelpersOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.overloaded-indexers";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class KeyedValues
                {
                    private int numericValue;
                    private int namedValue;

                    public int this[int key]
                    {
                        get => numericValue + key;
                        set => numericValue = value - key;
                    }

                    public int this[string key]
                    {
                        get => namedValue + key.Length;
                        set => namedValue = value - key.Length;
                    }
                }

                public sealed class Consumer
                {
                    public int WriteAndRead(KeyedValues values)
                    {
                        values[2] = 8;
                        values["x"] = 10;
                        return values[2] + values["x"];
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();
        var indexers = fixture.GetType("KeyedValues")
            .GetMembers()
            .OfType<IPropertySymbol>()
            .Where(static property => property.IsIndexer)
            .ToArray();
        var getterHelpers = indexers
            .Select(static property => Util.GetMemberIndexerAccessorHelperName(property.GetMethod!))
            .ToArray();
        var setterHelpers = indexers
            .Select(static property => Util.GetMemberIndexerAccessorHelperName(property.SetMethod!))
            .ToArray();

        Assert.AreEqual(2, indexers.Length, scenarioId);
        Assert.AreNotEqual(getterHelpers[0], getterHelpers[1], scenarioId);
        Assert.AreNotEqual(setterHelpers[0], setterHelpers[1], scenarioId);
        Assert.IsNotNull(script, scenarioId);
        foreach (var helper in getterHelpers.Concat(setterHelpers))
            StringAssert.Contains(script, helper + "(", StringComparison.Ordinal, scenarioId);

        Assert.IsFalse(script.Contains("get this[]", StringComparison.Ordinal), script);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-overloaded-indexers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "overloaded-indexers.mjs");
            var testPath = Path.Combine(root, "overloaded-indexers.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Consumer, KeyedValues } from "./overloaded-indexers.mjs";

                globalThis.__jazorTest("overloaded C# indexers remain symbol-bound", () => {
                  const consumer = new Consumer();
                  const actual = consumer.WriteAndRead(new KeyedValues());
                  if (actual !== 18)
                    throw new Error(`expected 18, got ${actual}`);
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
    public async Task ConvertModule_Loops_PreserveContinueUpdatesBreakAndDoWhileOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.loop-control-flow";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class BatchProcessor
                {
                    public int SumOddUntil(int upperBound)
                    {
                        var total = 0;
                        for (var value = 0; value < upperBound; value++)
                        {
                            if (value % 2 == 0)
                                continue;

                            total += value;
                            if (total >= 9)
                                break;
                        }

                        return total;
                    }

                    public int CountDown(int value)
                    {
                        var visits = 0;
                        do
                        {
                            visits++;
                            value--;
                        }
                        while (value > 0);

                        return visits;
                    }

                    public int SumUntil(int[] values, int limit)
                    {
                        var total = 0;
                        foreach (var value in values)
                        {
                            if (value < 0)
                                continue;

                            total += value;
                            if (total >= limit)
                                break;
                        }

                        return total;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "for (let value", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "do {", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "for (let value of values)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-loop-control-flow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "loop-control-flow.mjs");
            var testPath = Path.Combine(root, "loop-control-flow.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { BatchProcessor } from "./loop-control-flow.mjs";

                globalThis.__jazorTest("loop lowering retains C# continue, break, foreach, and do-while behavior", () => {
                  const processor = new BatchProcessor();
                  if (processor.SumOddUntil(7) !== 9)
                    throw new Error(`expected odd total 9, got ${processor.SumOddUntil(7)}`);
                  if (processor.CountDown(0) !== 1 || processor.CountDown(3) !== 3)
                    throw new Error("do-while did not execute exactly once for zero and once per positive input");
                  if (processor.SumUntil([-1, 4, 7, 9], 10) !== 11)
                    throw new Error("foreach did not skip negative values and stop after reaching the limit");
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
    public async Task ConvertModule_ForCapturedControlVariable_PreservesSingleCSharpBindingOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.for-captured-control-variable";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class CallbackReader
                {
                    public int ReadCapturedValues()
                    {
                        Func<int> first = null!;
                        Func<int> second = null!;
                        for (var i = 0; i < 2; i++)
                        {
                            if (i == 0)
                                first = () => i;
                            else
                                second = () => i;
                        }

                        return first() * 10 + second();
                    }

                    public int ReadCapturedLocalFunctionValues()
                    {
                        Func<int> first = null!;
                        Func<int> second = null!;
                        for (var i = 0; i < 2; i++)
                        {
                            int ReadCurrent() => i;
                            if (i == 0)
                                first = ReadCurrent;
                            else
                                second = ReadCurrent;
                        }

                        return first() * 10 + second();
                    }

                    public int ReadCapturedMultipleControlValues()
                    {
                        Func<int> captured = null!;
                        for (int index = 0, offset = 10; index < 2; index++, offset++)
                        {
                            captured = () => index + offset;
                        }

                        return captured();
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "let i = 0;", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "i < 2;", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("for (let i", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-for-captured-control-variable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "callback-reader.mjs");
            var testPath = Path.Combine(root, "callback-reader.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { CallbackReader } from "./callback-reader.mjs";

                globalThis.__jazorTest("closures over a C# for control variable observe its final value", () => {
                  const reader = new CallbackReader();
                  const lambda = reader.ReadCapturedValues();
                  const localFunction = reader.ReadCapturedLocalFunctionValues();
                  const multipleControls = reader.ReadCapturedMultipleControlValues();
                  if (lambda !== 22 || localFunction !== 22 || multipleControls !== 14)
                    throw new Error(`expected callbacks to observe final control values, got lambda=${lambda}, localFunction=${localFunction}, multipleControls=${multipleControls}`);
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
    public async Task ConvertModule_ForUpdateSequence_AwaitsAfterIncrementOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.for-update-await-sequence";
        var fixture = CompileModule(
            """
            using System.Threading.Tasks;

            public static class TestModule
            {
                public sealed class ProgressRecorder
                {
                    private string trace = "";

                    public string Trace => trace;

                    public async Task RunAsync()
                    {
                        for (var item = 0; item < 2; item++, await TickAsync(item))
                        {
                            trace += "body:" + item + ":";
                        }

                        trace += "done:";
                    }

                    private async Task TickAsync(int item)
                    {
                        trace += "tick:" + item + ":start:";
                        await Task.Yield();
                        trace += "tick:" + item + ":end:";
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "item = item + 1 | 0, await this.TickAsync(item)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "await Promise.resolve()", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-for-update-await-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "for-update-await.mjs");
            var testPath = Path.Combine(root, "for-update-await.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { ProgressRecorder } from "./for-update-await.mjs";

                globalThis.__jazorTest("for update increments before the awaited progress tick", async () => {
                  const recorder = new ProgressRecorder();
                  const run = recorder.RunAsync();
                  if (recorder.Trace !== "body:0:tick:1:start:")
                    throw new Error(`expected body item 0 then suspended tick 1, got ${recorder.Trace}`);

                  await run;
                  const expected = "body:0:tick:1:start:tick:1:end:body:1:tick:2:start:tick:2:end:done:";
                  if (recorder.Trace !== expected)
                    throw new Error(`expected increment/await update order ${expected}, got ${recorder.Trace}`);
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
    public async Task ConvertModule_ConditionalArrayIndexAndRange_CacheNullableReceiverOnceOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.conditional-array-index-and-range";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class SnapshotReader
                {
                    private int[]? current;
                    private int probes;

                    public int Probes => probes;

                    public void SetCurrent(int[]? value)
                    {
                        current = value;
                    }

                    private int[]? Probe()
                    {
                        probes++;
                        return current;
                    }

                    public int? ReadLast()
                    {
                        return Probe()?[^1];
                    }

                    public int[]? ReadInterior()
                    {
                        return Probe()?[1..^1];
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "== null ? undefined", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, ".length - 1", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, ".slice(1,", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-conditional-array-index-and-range-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "conditional-array-index-and-range.mjs");
            var testPath = Path.Combine(root, "conditional-array-index-and-range.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { SnapshotReader } from "./conditional-array-index-and-range.mjs";

                globalThis.__jazorTest("conditional array index and range access short-circuit and evaluate their receiver once", () => {
                  const reader = new SnapshotReader();
                  reader.SetCurrent(null);
                  const missingLast = reader.ReadLast();
                  const missingInterior = reader.ReadInterior();
                  if (missingLast != null || missingInterior != null)
                    throw new Error("conditional access did not preserve the nullable result");

                  reader.SetCurrent([3, 5, 8]);
                  const last = reader.ReadLast();
                  const interior = reader.ReadInterior();
                  if (last !== 8 || interior.length !== 1 || interior[0] !== 5)
                    throw new Error(`expected last=8 and interior=[5], got last=${last}, interior=${interior}`);
                  if (reader.Probes !== 4)
                    throw new Error(`expected four receiver probes, got ${reader.Probes}`);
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
    public async Task ConvertModule_NullableGetValueOrDefault_UsesSingleProbeAndUnderlyingDefaultOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.nullable-get-value-or-default";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class DefaultReader
                {
                    private int? next;
                    private int probes;

                    public int Probes => probes;

                    public void SetNext(int? value)
                    {
                        next = value;
                    }

                    private int? Probe()
                    {
                        probes++;
                        return next;
                    }

                    public int Read()
                    {
                        return Probe().GetValueOrDefault();
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "return this.Probe() ?? 0;", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-nullable-get-value-or-default-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "nullable-get-value-or-default.mjs");
            var testPath = Path.Combine(root, "nullable-get-value-or-default.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { DefaultReader } from "./nullable-get-value-or-default.mjs";

                globalThis.__jazorTest("Nullable GetValueOrDefault preserves a single nullable receiver evaluation", () => {
                  const reader = new DefaultReader();

                  reader.SetNext(null);
                  if (reader.Read() !== 0 || reader.Probes !== 1)
                    throw new Error(`expected null to produce 0 after one probe, got value=${reader.Read()} probes=${reader.Probes}`);

                  reader.SetNext(undefined);
                  if (reader.Read() !== 0 || reader.Probes !== 2)
                    throw new Error(`expected undefined to produce 0 after one probe, got value=${reader.Read()} probes=${reader.Probes}`);

                  reader.SetNext(23);
                  if (reader.Read() !== 23 || reader.Probes !== 3)
                    throw new Error(`expected 23 after one probe, got value=${reader.Read()} probes=${reader.Probes}`);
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
    public async Task ConvertModule_NullableGetValueOrDefaultWithDefault_EvaluatesFallbackBeforeCoalescingOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.nullable-get-value-or-default-with-default";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class DefaultReader
                {
                    private int? next;
                    private int receiverProbes;
                    private int defaultProbes;

                    public int ReceiverProbes => receiverProbes;

                    public int DefaultProbes => defaultProbes;

                    public void SetNext(int? value)
                    {
                        next = value;
                    }

                    private int? Probe()
                    {
                        receiverProbes++;
                        return next;
                    }

                    private int Fallback()
                    {
                        defaultProbes++;
                        return receiverProbes * 100 + defaultProbes;
                    }

                    public int Read()
                    {
                        return Probe().GetValueOrDefault(Fallback());
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "(nullable, defaultValue) => nullable ?? defaultValue", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "(this.Probe(), this.Fallback())", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-nullable-get-value-or-default-with-default-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "nullable-get-value-or-default-with-default.mjs");
            var testPath = Path.Combine(root, "nullable-get-value-or-default-with-default.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { DefaultReader } from "./nullable-get-value-or-default-with-default.mjs";

                globalThis.__jazorTest("Nullable GetValueOrDefault(defaultValue) evaluates receiver then fallback exactly once", () => {
                  const reader = new DefaultReader();

                  reader.SetNext(23);
                  if (reader.Read() !== 23 || reader.ReceiverProbes !== 1 || reader.DefaultProbes !== 1)
                    throw new Error(`expected populated carrier to keep 23 while eagerly probing fallback, got receiver=${reader.ReceiverProbes} fallback=${reader.DefaultProbes}`);

                  reader.SetNext(null);
                  if (reader.Read() !== 202 || reader.ReceiverProbes !== 2 || reader.DefaultProbes !== 2)
                    throw new Error(`expected null carrier fallback 202 after receiver-first evaluation, got value=${reader.Read()} receiver=${reader.ReceiverProbes} fallback=${reader.DefaultProbes}`);

                  reader.SetNext(undefined);
                  if (reader.Read() !== 303 || reader.ReceiverProbes !== 3 || reader.DefaultProbes !== 3)
                    throw new Error(`expected undefined carrier fallback 303 after receiver-first evaluation, got value=${reader.Read()} receiver=${reader.ReceiverProbes} fallback=${reader.DefaultProbes}`);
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
    public async Task ConvertModule_NullableValue_UsesSingleProbeAndThrowsOnEmptyCarrierOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.nullable-value";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class RequiredReader
                {
                    private int? next;
                    private int probes;

                    public int Probes => probes;

                    public void SetNext(int? value)
                    {
                        next = value;
                    }

                    private int? Probe()
                    {
                        probes++;
                        return next;
                    }

                    public int Read()
                    {
                        return Probe().Value;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "return this.Probe() ??", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(
            script,
            "InvalidOperationException: Nullable object must have a value.",
            StringComparison.Ordinal,
            scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-nullable-value-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "nullable-value.mjs");
            var testPath = Path.Combine(root, "nullable-value.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { RequiredReader } from "./nullable-value.mjs";

                globalThis.__jazorTest("Nullable Value preserves one receiver evaluation and its empty-carrier failure", () => {
                  const reader = new RequiredReader();
                  const expectedError = "InvalidOperationException: Nullable object must have a value.";

                  reader.SetNext(23);
                  if (reader.Read() !== 23 || reader.Probes !== 1)
                    throw new Error(`expected populated nullable to return 23 after one probe, got value=${reader.Read()} probes=${reader.Probes}`);

                  reader.SetNext(null);
                  let nullMessage = "";
                  try {
                    reader.Read();
                  } catch (error) {
                    nullMessage = error.message;
                  }
                  if (nullMessage !== expectedError || reader.Probes !== 2)
                    throw new Error(`expected null to fail after one probe, got message=${nullMessage} probes=${reader.Probes}`);

                  reader.SetNext(undefined);
                  let undefinedMessage = "";
                  try {
                    reader.Read();
                  } catch (error) {
                    undefinedMessage = error.message;
                  }
                  if (undefinedMessage !== expectedError || reader.Probes !== 3)
                    throw new Error(`expected undefined to fail after one probe, got message=${undefinedMessage} probes=${reader.Probes}`);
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
    public async Task ConvertModule_StringFormattingIntrinsics_PreserveComposedValue()
    {
        const string scenarioId = "ast-converter-runtime-class.string-formatting-intrinsics";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class LabelFormatter
                {
                    public string FormatLabels()
                    {
                        string[] labels = ["red", "blue"];
                        return string.Join("/", labels).ToUpperInvariant().PadLeft(10, '*');
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/StringModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(
            script,
            "return _7894e0294f780eb5(_f269cd27a4bbd549(\"/\", labels).toUpperCase(), 10, \"*\");",
            StringComparison.Ordinal,
            scenarioId);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public async Task ConvertModule_DirectLocalFunctionCalls_PreserveReceiverInNestedCallbacks()
    {
        const string scenarioId = "ast-converter-runtime-class.local-function-direct-receiver";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Counter
                {
                    public int Value;

                    public Action<int> CreateIncrementer()
                    {
                        return amount => Forward(amount);

                        void Forward(int amount) => Increment(amount);

                        void Increment(int amount)
                        {
                            Action update = () => { Value += amount; };
                            update();
                        }
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "Forward.call(this, amount)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Increment.call(this, amount)", StringComparison.Ordinal, scenarioId);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-local-function-direct-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var testPath = Path.Combine(root, "counter.test.mjs");
            await File.WriteAllTextAsync(Path.Combine(root, "counter.mjs"), script);
            await File.WriteAllTextAsync(testPath,
                """
                import { Counter } from "./counter.mjs";

                globalThis.__jazorTest("direct local calls preserve the instance through nested callbacks", () => {
                  const counter = new Counter();
                  const increment = counter.CreateIncrementer();
                  increment(2);
                  increment(3);
                  if (counter.Value !== 5)
                    throw new Error(`expected counter value 5, got ${counter.Value}`);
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
    public async Task ConvertModule_InstanceCapturingLocalFunctionDelegate_PreservesReceiverWhenDetached()
    {
        const string scenarioId = "ast-converter-runtime-class.local-function-delegate-bound-receiver";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Counter
                {
                    public int Value;

                    public Func<int> CreateIncrementer()
                    {
                        int Increment()
                        {
                            Value++;
                            return Value;
                        }

                        return Increment;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "Increment.bind(this)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-local-function-delegate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "counter.mjs");
            var testPath = Path.Combine(root, "counter.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Counter } from "./counter.mjs";

                globalThis.__jazorTest("instance-capturing local function remains bound after callback detaches", () => {
                  const counter = new Counter();
                  const increment = counter.CreateIncrementer();
                  const first = increment();
                  const second = increment();
                  if (first !== 1 || second !== 2 || counter.Value !== 2)
                    throw new Error(`expected detached callback results 1, 2 and counter value 2; got ${first}, ${second}, ${counter.Value}`);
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
    public async Task ConvertModule_MethodGroupFromSideEffectingReceiver_EvaluatesAndBindsOnce()
    {
        const string scenarioId = "ast-converter-runtime-class.method-group-side-effecting-receiver";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Counter
                {
                    public int Value;

                    public int Increment()
                    {
                        Value++;
                        return Value;
                    }
                }

                public sealed class CounterFactory
                {
                    private readonly Counter counter = new();

                    public int Reads;

                    public Counter GetCounter()
                    {
                        Reads++;
                        return counter;
                    }

                    public Func<int> CreateIncrementer() => GetCounter().Increment;

                    public int Value => counter.Value;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, ".bind(", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-method-group-receiver-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "counter-factory.mjs");
            var testPath = Path.Combine(root, "counter-factory.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { CounterFactory } from "./counter-factory.mjs";

                globalThis.__jazorTest("method-group receiver is evaluated once and remains bound after callback detaches", () => {
                  const factory = new CounterFactory();
                  const Increment = factory.CreateIncrementer();
                  const first = Increment();
                  const second = Increment();
                  if (factory.Reads !== 1 || first !== 1 || second !== 2 || factory.Value !== 2)
                    throw new Error(`expected one receiver read and detached results 1, 2; got reads=${factory.Reads}, results=${first},${second}, value=${factory.Value}`);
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
    [DataRow("public sealed class Collection { public Cursor GetEnumerator() => new Cursor(); } public struct Cursor { public int Current => 1; public bool MoveNext() => false; }", "var")]
    [DataRow("public sealed class Collection { public Cursor GetEnumerator() => new Cursor(); } public sealed class Cursor { public int Current => 1; public bool MoveNext() => false; }", "long")]
    [DataRow("public class Base { } public class Derived : Base { } public sealed class Collection { public Cursor GetEnumerator() => new Cursor(); } public sealed class Cursor { public Base Current => new Base(); public bool MoveNext() => true; }", "Derived")]
    [DataRow("public sealed class Collection { public Cursor GetEnumerator() => new Cursor(); } public sealed class Cursor { public int Current => 1; public bool MoveNext() => true; }", "object")]
    public async Task ConvertModule_SourceForEach_RejectsUnmodeledCursorSemantics(string declarations, string variableType)
    {
        var fixture = CompileModule($$"""
            public static class TestModule
            {
                {{declarations}}
                public static void Run() { foreach ({{variableType}} value in new Collection()) { } }
            }
            """, nameof(ConvertModule_SourceForEach_RejectsUnmodeledCursorSemantics));
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, "Source enumerator patterns");
        var authored = fixture.SemanticModel.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan);
        StringAssert.Contains(authored, $"foreach ({variableType} value in new Collection())");
    }

    [TestMethod]
    public async Task ConvertModule_RefSourceForEach_RejectsAuthoredRefReturn()
    {
        var fixture = CompileModule("""
            public static class TestModule
            {
                public static void Run() { foreach (ref int item in new Collection()) { } }
                public sealed class Collection { public Cursor GetEnumerator() => new Cursor(); }
                public sealed class Cursor
                {
                    private int _value;
                    public ref int Current => ref _value;
                    public bool MoveNext() => false;
                }
            }
            """, nameof(ConvertModule_RefSourceForEach_RejectsAuthoredRefReturn));
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, "by-value Current");
        StringAssert.Contains(fixture.SemanticModel.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan),
            "foreach (ref int item in new Collection())");
    }

    [TestMethod]
    public async Task ConvertModule_AsyncSourceForEach_RejectsOptionalCancellationTokenAtLoop()
    {
        var fixture = CompileModule("""
            using System.Threading;
            using System.Threading.Tasks;
            public static class TestModule
            {
                public async static Task Run() { await foreach (var item in new Cursor()) { } }
                public sealed class Cursor
                {
                    public Cursor GetAsyncEnumerator(CancellationToken token = default) => this;
                    public int Current => 1;
                    public Task<bool> MoveNextAsync() => Task.FromResult(false);
                }
            }
            """, "ast-converter.async-source-foreach-token");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(
            new AstConverter(fixture.Module, fixture.SemanticModel).Convert);
        Assert.Contains("parameterless instance members", failure.Message);
        Assert.Contains("await foreach (var item in new Cursor())",
            fixture.SemanticModel.SyntaxTree.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_AsyncSourceForEach_MatchesClrCursorAndDisposalOrder()
    {
        var fixture = CompileModule("""
            using System;
            using System.Threading.Tasks;
            public static class TestModule
            {
                private static string trace = "";
                private static int mode;
                public sealed class Source
                {
                    public Cursor GetAsyncEnumerator()
                    {
                        trace += "G";
                        if (mode == 4) throw new Exception();
                        return new Cursor();
                    }
                }
                public sealed class Cursor : IAsyncDisposable
                {
                    private int index;
                    public int Current
                    {
                        get { trace += "C"; if (mode == 6) throw new Exception(); return index; }
                    }
                    public Task<bool> MoveNextAsync()
                    {
                        trace += "M";
                        if (mode == 5) throw new Exception();
                        return Task.FromResult(++index <= 2);
                    }
                    async ValueTask IAsyncDisposable.DisposeAsync()
                    {
                        trace += "D";
                        await Task.CompletedTask;
                        trace += "F";
                    }
                }
                public class Bare
                {
                    private bool started;
                    public Bare GetAsyncEnumerator() => this;
                    public bool Current => true;
                    public async ValueTask<bool> MoveNextAsync()
                    {
                        await Task.CompletedTask;
                        trace += "V";
                        var next = !started;
                        started = true;
                        return next;
                    }
                }
                public sealed class DisposableBare : Bare, IAsyncDisposable
                {
                    async ValueTask IAsyncDisposable.DisposeAsync()
                    {
                        await Task.CompletedTask;
                        trace += "Q";
                    }
                }
                public static async Task<string> Run(int selection)
                {
                    trace = "";
                    mode = selection;
                    try
                    {
                        if (mode >= 7)
                        {
                            Bare cursor = mode == 7 ? new Bare() : new DisposableBare();
                            await foreach (var item in cursor) if (item) trace += "N";
                        }
                        else
                        {
                            await foreach (var item in new Source())
                            {
                                trace += "B" + item;
                                if (mode == 1) break;
                                if (mode == 2) return trace + "R";
                                if (mode == 3) throw new Exception();
                            }
                        }
                    }
                    catch { trace += "X"; }
                    return trace + "Z";
                }
            }
            """, "ast-converter.async-source-foreach");
        using var image = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(image);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        image.Position = 0;
        var loadContext = new System.Runtime.Loader.AssemblyLoadContext(null, isCollectible: true);
        var expected = new List<string>();
        try
        {
            var method = loadContext.LoadFromStream(image).GetType("TestModule")!.GetMethod("Run")!;
            for (var mode = 0; mode < 9; mode++)
                expected.Add(await (Task<string>)method.Invoke(null, [mode])!);
        }
        finally
        {
            loadContext.Unload();
        }

        Assert.AreEqual("VNVZ", expected[7]);
        Assert.AreEqual("VNVZ", expected[8]);

        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        var root = Path.Combine(RepositoryTemp.Root, "jazor-async-source-foreach-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "module.mjs"), module!.ToKnRECMAScript());
            var test = Path.Combine(root, "module.test.mjs");
            await File.WriteAllTextAsync(test, """
                import assert from "node:assert/strict";
                import { Run } from "./module.mjs";
                globalThis.__jazorTest("async cursor ordering", async () => {
                """ + string.Join(Environment.NewLine, expected.Select((value, index) =>
                    FormattableString.Invariant($"assert.equal(await Run({index}), {System.Text.Json.JsonSerializer.Serialize(value)});")))
                + "\n});");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, test, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_SourceForEach_MatchesClrCursorAndDisposalOrder()
    {
        const string scenario = "source-foreach";
        var fixture = CompileModule("""
            using System;
            public static class TestModule
            {
                public class Trace
                {
                    public string Log = "";
                    public int Mode;
                    public Collection Acquire() { Log += "A"; return new Collection(this); }
                    public void Iterate()
                    {
                        if (Mode == 11)
                        {
                            foreach (object? value in new References()) { if (value == null) Log += "U"; }
                            return;
                        }
                        foreach (var value in Acquire())
                        {
                            Log += "B" + value;
                            if (Mode == 1) break;
                            if (Mode == 2) return;
                            if (Mode == 3) throw new Exception("body");
                            if (Mode == 4)
                            {
                                foreach (var nested in Acquire()) { Log += "N" + nested; break; }
                            }
                            continue;
                        }
                        Log += "Z";
                    }
                }
                public class References
                {
                    public ReferenceCursor GetEnumerator() => new ReferenceCursor();
                }
                public sealed class ReferenceCursor
                {
                    private bool _started;
                    public string? Current => null;
                    public bool MoveNext()
                    {
                        if (_started) return false;
                        _started = true;
                        return true;
                    }
                }
                public class Collection
                {
                    private readonly Trace _trace;
                    public Collection(Trace trace) { _trace = trace; }
                    public Cursor GetEnumerator()
                    {
                        _trace.Log += "E";
                        if (_trace.Mode == 5) throw new Exception("acquire");
                        return _trace.Mode == 6 ? new Cursor(_trace) : new DisposableCursor(_trace);
                    }
                }
                public class Cursor
                {
                    protected readonly Trace Trace;
                    private int _index;
                    public Cursor(Trace trace) { Trace = trace; }
                    public bool MoveNext()
                    {
                        Trace.Log += "M";
                        if (Trace.Mode == 7) throw new Exception("move");
                        return Trace.Mode != 8 && ++_index <= 2;
                    }
                    public int Current
                    {
                        get
                        {
                            Trace.Log += "C";
                            if (Trace.Mode == 9) throw new Exception("current");
                            return _index;
                        }
                    }
                }
                public sealed class DisposableCursor : Cursor, IDisposable
                {
                    public DisposableCursor(Trace trace) : base(trace) { }
                    void IDisposable.Dispose()
                    {
                        Trace.Log += "D";
                        if (Trace.Mode == 10) throw new Exception("dispose");
                    }
                }
                public static string Run(int mode)
                {
                    var trace = new Trace { Mode = mode };
                    try { trace.Iterate(); }
                    catch { trace.Log += "X"; }
                    return trace.Log;
                }
            }
            """, scenario);
        using var assembly = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(assembly);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        assembly.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(scenario, isCollectible: true);
        var root = RepositoryTemp.CreateDirectory("jazor-source-foreach-");
        try
        {
            var run = context.LoadFromStream(assembly).GetType("TestModule")!
                .GetMethod("Run")!.CreateDelegate<Func<int, string>>();
            var expected = Enumerable.Range(0, 12).Select(run).ToArray();
            var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
            Assert.IsNotNull(module);
            var script = module.ToKnRECMAScript();
            Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript());
            await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(root);
            await File.WriteAllTextAsync(Path.Combine(root, "scenario.mjs"), script);
            var testPath = Path.Combine(root, "scenario.test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import assert from "node:assert/strict";
                import { Run } from "./scenario.mjs";
                globalThis.__jazorTest("source foreach matches CLR", () => {
                    const expected = {{System.Text.Json.JsonSerializer.Serialize(expected)}};
                    for (const [mode, trace] of expected.entries())
                        assert.equal(Run(mode), trace, "mode " + mode);
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            context.Unload();
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_CustomForEachDeconstruction_MatchesExplicitBodyAndClr()
    {
        const string scenarioId = "ast-converter-runtime-class.custom-foreach-deconstruction";
        const string loopBody = """
            Trace += "B" + id;
            if (id == 2) continue;
            if (id == 4) break;
            callbacks[count++] = () => id * 100 + other;
            """;
        var fixture = CompileModule(
            $$"""
            using System;
            using System.Collections.Generic;

            public static class TestModule
            {
                public static string Trace;
                public static int FailAt;

                public sealed class Leaf(int value)
                {
                    public void Deconstruct(out int id, out int ignored)
                    {
                        Trace += "L" + value;
                        if (value == FailAt) throw new Exception();
                        id = value;
                        ignored = -1;
                    }
                }

                public sealed record Coordinates(int X, int Y);

                public sealed class Entry(int value)
                {
                    public void Deconstruct(out Leaf left, out Leaf right)
                    {
                        Trace += "E" + value;
                        left = new Leaf(value);
                        right = new Leaf(value + 10);
                    }
                }

                public static Entry[] ReadItems()
                {
                    Trace += "R";
                    return [new Entry(1), new Entry(2), new Entry(3), new Entry(4), new Entry(5)];
                }

                public static string Run(bool header, int failAt)
                {
                    Trace = "";
                    FailAt = failAt;
                    var callbacks = new Func<int>[5];
                    int count = 0;
                    try
                    {
                        if (header)
                        {
                            foreach (var ((id, _), (other, _)) in ReadItems())
                            {
                                {{loopBody}}
                            }
                        }
                        else
                        {
                            foreach (var item in ReadItems())
                            {
                                var ((id, _), (other, _)) = item;
                                {{loopBody}}
                            }
                        }
                    }
                    catch { Trace += "!"; }
                    for (int i = 0; i < count; ++i)
                        Trace += "C" + callbacks[i]();
                    return Trace;
                }

                public static string RunNestedContainers()
                {
                    Trace = "";
                    FailAt = -1;
                    var rows = new Dictionary<int, (Leaf Item, int Tag)> { [3] = (new Leaf(5), 8) };
                    foreach (var (key, ((value, _), tag)) in rows)
                        Trace += "B" + key + "," + value + "," + tag;
                    (Leaf, Coordinates)[] incomplete = [(new Leaf(7), null)];
                    try
                    {
                        foreach (var ((undefined, _), (x, _)) in incomplete)
                            Trace += "B" + undefined + x;
                    }
                    catch { Trace += "!"; }
                    return Trace;
                }
            }
            """,
            scenarioId);

        using var assembly = new MemoryStream();
        var compilation = fixture.SemanticModel.Compilation;
        var emit = compilation.Emit(assembly);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        assembly.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(scenarioId, isCollectible: true);
        var root = RepositoryTemp.CreateDirectory("jazor-custom-foreach-");
        try
        {
            var type = context.LoadFromStream(assembly).GetType("TestModule")!;
            var run = type.GetMethod("Run")!.CreateDelegate<Func<bool, int, string>>();
            var cases = new[] { -1, 3, 12 }.Select(failAt =>
            {
                var expected = run(false, failAt);
                Assert.AreEqual(expected, run(true, failAt));
                return new { failAt, expected };
            }).ToArray();
            var nested = type.GetMethod("RunNestedContainers")!.CreateDelegate<Func<string>>()();

            var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
            Assert.IsNotNull(module);
            var script = module.ToKnRECMAScript();
            Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript());
            await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(root);
            await File.WriteAllTextAsync(Path.Combine(root, "scenario.mjs"), script);
            var testPath = Path.Combine(root, "scenario.test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import assert from "node:assert/strict";
                import { Run, RunNestedContainers } from "./scenario.mjs";
                globalThis.__jazorTest("foreach runs the CLR deconstruction protocol per iteration", () => {
                    for (const { failAt, expected } of {{System.Text.Json.JsonSerializer.Serialize(cases)}}) {
                        assert.equal(Run(true, failAt), expected, "loop header, failAt=" + failAt);
                        assert.equal(Run(false, failAt), expected, "explicit body, failAt=" + failAt);
                    }
                    assert.equal(RunNestedContainers(), {{System.Text.Json.JsonSerializer.Serialize(nested)}});
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            context.Unload();
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_SourceExtensionDeconstruction_MatchesClrDispatchAndEvaluationOrder()
    {
        const string scenarioId = "ast-converter-runtime-class.source-extension-deconstruction";
        var fixture = CompileModule(
            """
            using Selected;

            public static class TestModule
            {
                public sealed class Recorder
                {
                    public string Trace = "";
                    public int First { set { Trace += "A" + value; } }
                    public int Second { set { Trace += "B" + value; } }
                }

                public sealed class Group
                {
                    public C Item;
                }

                public sealed class WithInstance
                {
                    public Recorder State;
                    public void Deconstruct(out int left, out int right)
                    {
                        State.Trace += "I";
                        left = 7;
                        right = 8;
                    }
                }

                private static Recorder Target(Recorder state, string label)
                {
                    state.Trace += label;
                    return state;
                }

                private static C Receiver(C value)
                {
                    value.State.Trace += "R";
                    return value;
                }

                public static string Run()
                {
                    var state = new Recorder();
                    var pair = new C { State = state };
                    var (first, second) = Receiver(pair);
                    state.Trace += "V" + first + second;

                    var assigned = ((Target(state, "L").First, Target(state, "M").Second) = Receiver(pair));
                    state.Trace += "T" + assigned.Item1 + assigned.Item2;

                    foreach (var ((left, right), tag) in new[] { new Group { Item = pair } })
                        state.Trace += "F" + left + right + tag;
                    var nested = (((first, _), _) = new Group { Item = pair });
                    state.Trace += "T" + nested.Item1.Item1 + nested.Item1.Item2 + nested.Item2;
                    var ((a, b), _) = (Receiver(pair), Target(state, "K"));
                    state.Trace += "P" + a + b;

                    var (instanceLeft, instanceRight) = new WithInstance { State = state };
                    state.Trace += "V" + instanceLeft + instanceRight;

                    C missing = null;
                    var (nullLeft, nullRight) = missing;
                    return state.Trace + "N" + nullLeft + nullRight;
                }
            }

            public sealed class C
            {
                public TestModule.Recorder State;
            }

            namespace Selected
            {
                public static class Ext
                {
                    public static void Deconstruct(this C value, out int left, out int right)
                    {
                        if (value == null)
                        {
                            left = 4;
                            right = 5;
                            return;
                        }

                        value.State.Trace += "E";
                        left = 1;
                        right = 2;
                    }

                    public static void Deconstruct(this object value, out int left, out int right)
                    {
                        left = 80;
                        right = 81;
                    }

                    public static void Deconstruct(this TestModule.Group value, out C item, out int tag)
                    {
                        value.Item.State.Trace += "G";
                        item = value.Item;
                        tag = 3;
                    }

                    public static void Deconstruct(this TestModule.WithInstance value, out int left, out int right)
                    {
                        value.State.Trace += "X";
                        left = 90;
                        right = 91;
                    }
                }
            }

            namespace Other
            {
                public static class Ext
                {
                    public static void Deconstruct(this C value, out int left, out int right)
                    {
                        left = 98;
                        right = 99;
                    }
                }
            }
            """,
            scenarioId);

        using var assembly = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(assembly);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        assembly.Position = 0;
        var context = new System.Runtime.Loader.AssemblyLoadContext(scenarioId, isCollectible: true);
        var root = RepositoryTemp.CreateDirectory("jazor-extension-deconstruction-");
        try
        {
            var type = context.LoadFromStream(assembly).GetType("TestModule")!;
            var expected = type.GetMethod("Run")!.CreateDelegate<Func<string>>()();
            // CLR evaluates both assignment receivers before the RHS and invokes each setter after Deconstruct.
            Assert.AreEqual("REV12LMREA1B2T12GEF123GET123RKEP12IV78N45", expected);

            var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
            Assert.IsNotNull(module);
            var script = module.ToKnRECMAScript();
            Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript());
            await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(root);
            await File.WriteAllTextAsync(Path.Combine(root, "scenario.mjs"), script);
            var testPath = Path.Combine(root, "scenario.test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import assert from "node:assert/strict";
                import { Run } from "./scenario.mjs";
                globalThis.__jazorTest("extension deconstruction follows the CLR trace", () => {
                    assert.equal(Run(), {{System.Text.Json.JsonSerializer.Serialize(expected)}});
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            context.Unload();
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConvertModule_NestedRecordForEachDeconstruction_PreservesStructuralBindings()
    {
        const string scenarioId = "ast-converter-runtime-class.nested-record-foreach-deconstruction";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed record ReleaseMetric(string Id, int Pending);

                public sealed record ReleaseStage(string Name, ReleaseMetric Metric);

                public sealed class ReleaseQueue
                {
                    public int SumReadyPending()
                    {
                        ReleaseStage[] stages =
                        [
                            new ReleaseStage("ready", new ReleaseMetric("a", 2)),
                            new ReleaseStage("skip", new ReleaseMetric("b", 8)),
                            new ReleaseStage("ready", new ReleaseMetric("c", 3))
                        ];
                        int total = 0;
                        foreach (var (name, (_, pending)) in stages)
                        {
                            if (name == "ready")
                                total += pending;
                        }

                        return total;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "for (let { Name: name, Metric: {", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-nested-record-foreach-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "release-queue.mjs");
            var testPath = Path.Combine(root, "release-queue.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { ReleaseQueue } from "./release-queue.mjs";

                globalThis.__jazorTest("nested record foreach binding retains the selected nested property", () => {
                  const queue = new ReleaseQueue();
                  const total = queue.SumReadyPending();
                  if (total !== 5)
                    throw new Error(`expected ready pending total 5, got ${total}`);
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
    public async Task ConvertModule_ImplicitMemberFieldDefaults_PreserveCSharpValueSemantics()
    {
        const string scenarioId = "ast-converter-runtime-class.implicit-member-field-defaults";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Defaults
                {
                    public bool IsReady;
                    public char Marker;
                    public Half Fraction;
                    public long Total;
                    public Int128 Huge;
                    public string? Label;
                    public int? Retry;
                    public (int Count, bool Enabled) State;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "IsReady = false", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Marker = \"\\0\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Fraction = 0", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Total = 0n", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Huge = 0n", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Label = null", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Retry = null", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "State = { Count: 0, Enabled: false }", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-field-defaults-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "defaults.mjs");
            var testPath = Path.Combine(root, "defaults.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Defaults } from "./defaults.mjs";

                globalThis.__jazorTest("implicit member fields use C# defaults instead of undefined", () => {
                  const value = new Defaults();
                  if (value.IsReady !== false || value.Marker !== "\0" || value.Fraction !== 0 || value.Total !== 0n || value.Huge !== 0n || value.Label !== null || value.Retry !== null)
                    throw new Error("scalar C# member defaults were not preserved");
                  if (value.State.Count !== 0 || value.State.Enabled !== false)
                    throw new Error("tuple C# member defaults were not preserved");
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
    public async Task ConvertModule_ImplicitKnownClrValueFieldDefaults_ImportBoundConstructors()
    {
        const string scenarioId = "ast-converter-runtime-class.implicit-known-clr-value-field-defaults";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Schedule
                {
                    public DateTime CreatedAt;
                    public DateTimeOffset PublishedAt;
                    public DateOnly DueDate;
                    public TimeOnly StartTime;
                    public TimeSpan Duration;
                    public Guid Id;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/DateTimeModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/DateTimeOffsetModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/DateOnlyModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/TimeOnlyModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/TimeSpanModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "from \"./clr/System/GuidModule.js\"", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "CreatedAt = _bfa8ee5dd46e2005()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "PublishedAt = _12b4f3f1dc14bea9()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "DueDate = _5f8053a9657a0844()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "StartTime = _9f78f92d0753f4cf()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Duration = _5af0f6ad850e6702()", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Id = _0e58e51018e846d2()", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public async Task ConvertModule_ImplicitSourceReferenceFieldDefault_UsesNullWithoutExternalFallback()
    {
        const string scenarioId = "ast-converter-runtime-class.implicit-source-reference-field-default";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Session
                {
                }

                public sealed class Dashboard
                {
                    public Session CurrentSession;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "class Dashboard", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "CurrentSession = null", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("import ", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public async Task ConvertModule_ImplicitErasedUnionFieldDefault_UsesNoBranchNull()
    {
        const string scenarioId = "ast-converter-runtime-class.implicit-erased-union-field-default";
        var fixture = CompileModule(
            """
            using ECMAScript;

            public static class TestModule
            {
                public sealed class NavigationTarget
                {
                    public RouteLocationRaw Route;
                }
            }
            """,
            scenarioId,
            MetadataReference.CreateFromFile(typeof(ECMAScript.RouteLocationRaw).Assembly.Location));
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "Route = null", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("RouteLocationRaw", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public void ConvertRuntimeClass_ExternalBase_RejectsUnboundInheritance()
    {
        const string scenarioId = "ast-converter-runtime-class.external-base-rejected";
        var fixture = CompileModule(
            """
            [ECMAScript.ECMAScript, ECMAScript.Boundary]
            public class ExternalBase
            {
            }

            public static class TestModule
            {
                public sealed class Derived : ExternalBase
                {
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var exception = Assert.ThrowsExactly<SymbolTransformationException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Derived")));

        StringAssert.Contains(exception.Message, "runtime class does not support inheritance", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, "Derived : ExternalBase", StringComparison.Ordinal, scenarioId);
        Assert.AreEqual("ExternalBase", exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ModulePolicy_PredeclaredNestedHelperIsFlattenedToArtifactScope()
    {
        const string scenarioId = "ast-converter-runtime-class.predeclared-nested-helper";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Host
                {
                    public sealed class RenderHelper
                    {
                    }
                }
            }
            """,
            scenarioId);
        var helper = fixture.GetType("Host").GetTypeMembers("RenderHelper").Single();
        var declaredNames = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default)
        {
            [helper.OriginalDefinition] = "renderHelper"
        };
        var converter = new AstConverter(
            fixture.Module,
            fixture.SemanticModel,
            new AstConverterOptions(
                AstConverterProfile.Standard,
                DeclaredNames: declaredNames,
                ModulePolicy: FlattenNestedRuntimeClassModulePolicy.Instance));

        var module = await converter.Convert();
        var helperDeclaration = converter.ConvertRuntimeClass(helper);

        Assert.IsNotNull(module, scenarioId);
        var exportedHost = module!.Body.OfType<ExportNamedDeclaration>().Single();
        Assert.IsInstanceOfType<ClassDeclaration>(exportedHost.Declaration, scenarioId);
        Assert.AreEqual("Host", ((ClassDeclaration)exportedHost.Declaration).Id?.Name, scenarioId);
        Assert.IsFalse(
            module.ToKnRECMAScript().Contains("RenderHelper", StringComparison.Ordinal),
            scenarioId);
        Assert.AreEqual("renderHelper", helperDeclaration.Id?.Name, scenarioId);
        _ = new Parser().ParseModule(module.ToKnRECMAScript());
        _ = new Parser().ParseScript(helperDeclaration.ToKnRECMAScript());
    }

    [TestMethod]
    public async Task Convert_ModulePolicy_FlattenedNestedHelperKeepsCreationReferenceAndDeclarationAligned()
    {
        const string scenarioId = "ast-converter-runtime-class.flattened-nested-helper-creation-reference";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Host
                {
                    public RenderHelper Create() => new RenderHelper();

                    public sealed class RenderHelper
                    {
                    }
                }
            }
            """,
            scenarioId);
        var helper = fixture.GetType("Host").GetTypeMembers("RenderHelper").Single();
        var declaredNames = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default)
        {
            [helper.OriginalDefinition] = "renderHelper"
        };
        var converter = new AstConverter(
            fixture.Module,
            fixture.SemanticModel,
            new AstConverterOptions(
                AstConverterProfile.Standard,
                DeclaredNames: declaredNames,
                ModulePolicy: FlattenNestedRuntimeClassModulePolicy.Instance));

        var module = await converter.Convert();
        var helperDeclaration = converter.ConvertRuntimeClass(helper);

        Assert.IsNotNull(module, scenarioId);
        var moduleScript = module!.ToKnRECMAScript();
        var helperScript = helperDeclaration.ToKnRECMAScript();
        StringAssert.Contains(moduleScript, "new renderHelper", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(helperScript, "class renderHelper", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(moduleScript.Contains("new RenderHelper", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(moduleScript);
        _ = new Parser().ParseScript(helperScript);
    }

    [TestMethod]
    public void ConvertRuntimeClass_CanceledToken_StopsBeforeLowering()
    {
        const string scenarioId = "ast-converter-runtime-class.canceled-token";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Worker
                {
                }
            }
            """,
            scenarioId);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        _ = Assert.ThrowsExactly<OperationCanceledException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Worker"), cancellationSource.Token),
            scenarioId);
    }

    [TestMethod]
    public void ConvertRuntimeClass_ExpressionBodiedConstructor_PreservesBoundAssignment()
    {
        const string scenarioId = "ast-converter-runtime-class.expression-bodied-constructor";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Widget
                {
                    public int Value;

                    public Widget(int value) => Value = value;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var declaration = converter.ConvertRuntimeClass(fixture.GetType("Widget"));
        var script = declaration.ToKnRECMAScript();

        StringAssert.Contains(script, "constructor(value) {\n    this.Value = value;\n  }", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseScript(script);
    }

    [TestMethod]
    public void ConvertRuntimeClass_AbstractMembers_EmitNoMethodsAccessorsOrBackingFields()
    {
        const string scenarioId = "ast-converter-runtime-class.abstract-members-no-runtime-slots";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public abstract class Widget
                {
                    public abstract int Value { get; }
                    public abstract int Total { get; protected set; }
                    public abstract void Update();
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var declaration = converter.ConvertRuntimeClass(fixture.GetType("Widget"));

        Assert.IsEmpty(declaration.Body.Body, scenarioId);
    }

    [TestMethod]
    public async Task ConvertModule_AbstractMembers_DispatchToInheritedOverridesOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.abstract-member-dispatch";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public abstract class Base
                {
                    public abstract int Apply(int value);
                    public abstract int ReadOnly { get; }
                    public abstract int ReadWrite { get; set; }
                    public abstract int Restricted { get; protected set; }

                    public void SetRestricted(int value) => Restricted = value;
                }

                public class Implementation : Base
                {
                    private int total = 3;
                    public override int Apply(int value) => total += value;
                    public override int ReadOnly => total;
                    public override int ReadWrite
                    {
                        get => total;
                        set => total = value * 2;
                    }
                    public override int Restricted
                    {
                        get => total;
                        protected set => total = value + 10;
                    }
                }

                public sealed class Leaf : Implementation { }

                public abstract class InitBase
                {
                    protected int Stored { get; set; }
                    protected InitBase() { Value = 13; }
                    public abstract int Value { get; init; }
                }

                public sealed class InitLeaf : InitBase
                {
                    public override int Value { get => Stored; init => Stored = value; }
                }

                public static int RunInit() => new InitLeaf().Value;

                public abstract class SplitBase
                {
                    public int total = 3;
                    public abstract int GetterFirst { get; set; }
                    public abstract int SetterFirst { get; set; }
                }

                public abstract class SplitMiddle : SplitBase
                {
                    public override int GetterFirst => total += 2;
                    public override int SetterFirst { set => total = value * 5; }
                }

                public sealed class SplitLeaf : SplitMiddle
                {
                    public override int GetterFirst { set => total = value * 7; }
                    public override int SetterFirst => total += 3;
                }

                public static int Run()
                {
                    Base value = new Leaf();
                    System.Func<int, int> bound = value.Apply;
                    int direct = value.Apply(2);
                    int fromDelegate = bound(4);
                    return direct * 100 + fromDelegate * 10 + value.ReadOnly;
                }

                public static int RunProperties()
                {
                    Base value = new Leaf();
                    value.ReadWrite = 4;
                    int readWrite = value.ReadWrite;
                    value.SetRestricted(5);
                    return readWrite * 1000 + value.Restricted * 10 + value.ReadOnly;
                }

                public static int RunSplitAccessors()
                {
                    SplitBase value = new SplitLeaf();
                    value.GetterFirst = 4;
                    int afterLeafSetter = value.GetterFirst;
                    value.SetterFirst = 3;
                    int afterMiddleSetter = value.SetterFirst;
                    return afterLeafSetter * 10000 + afterMiddleSetter * 100 + value.GetterFirst;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        var module = await converter.Convert();
        Assert.IsNotNull(module, scenarioId);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-abstract-members-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(Path.Combine(root, "classes.mjs"), module.ToKnRECMAScript());
            await File.WriteAllTextAsync(testPath, """
                import { Run, RunProperties, RunSplitAccessors, RunInit } from './classes.mjs';

                globalThis.__jazorTest('abstract method dispatch and bound receiver', () => {
                    const actual = Run();
                    if (actual !== 599) throw new Error(`expected 599 from method dispatch, got ${actual}`);
                });
                globalThis.__jazorTest('abstract getter and setter dispatch', () => {
                    const actual = RunProperties();
                    if (actual !== 8165) throw new Error(`expected 8165 from property dispatch, got ${actual}`);
                });
                globalThis.__jazorTest('getter and setter overrides split across classes', () => {
                    const actual = RunSplitAccessors();
                    if (actual !== 301820) throw new Error(`expected 301820 from split accessor dispatch, got ${actual}`);
                });
                globalThis.__jazorTest('abstract init setter called from a base constructor', () => {
                    const actual = RunInit();
                    if (actual !== 13) throw new Error(`expected 13, got ${actual}`);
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
    public void Roslyn_AbstractClassCreation_ReportsAuthoredType()
    {
        var tree = CSharpSyntaxTree.ParseText(
            """
            public static class TestModule
            {
                public abstract class Base
                {
                    public abstract int Value { get; }
                }

                public static Base Create() => new Base();
            }
            """,
            TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("AbstractClassCreation", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var diagnostic = compilation.GetDiagnostics().Single(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.AreEqual("CS0144", diagnostic.Id);
        var creation = tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Single();
        Assert.IsTrue(creation.Span.Contains(diagnostic.Location.SourceSpan), diagnostic.ToString());
    }

    [TestMethod]
    public async Task ConvertModule_FieldLikeEvent_PreservesMulticastSnapshotProtocol()
    {
        const string scenarioId = "ast-converter-runtime-class.field-like-event-multicast-protocol";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public static void Subscribe(Emitter emitter, Action<int> handler)
                    => emitter.Changed += handler;

                public static void Unsubscribe(Emitter emitter, Action<int> handler)
                    => emitter.Changed -= handler;

                public sealed class Emitter
                {
                    public event Action<int>? Changed;

                    public event Func<int>? ValueRequested;

                    public string Trace { get; private set; } = "";

                    public int ArgumentReads { get; private set; }

                    public int HandlerReceiverReads { get; private set; }

                    public int EventReceiverReads { get; private set; }

                    public bool HasHandlers() => Changed is not null;

                    public bool IsEmptyByEquality() => Changed == null;

                    public bool IsNonEmptyByInequality() => Changed != null;

                    public bool IsEmptyByReversedEquality() => null == Changed;

                    public bool IsEmptyByConvertedEquality() => ((Action<int>?)Changed) == null;

                    public bool IsEmptyByTypedDefault() => GetEventReceiver().Changed == default(Action<int>);

                    public bool HasSnapshot()
                    {
                        var snapshot = Changed;
                        return default != snapshot;
                    }

                    public bool IsMissingOn(Emitter? other) => other?.Changed == default;

                    private static bool IsMissing<T>(T? value) where T : Delegate => value == null;

                    public bool IsMissingThroughGeneric() => IsMissing(Changed);

                    public bool IsEmptyByNullConstant()
                    {
                        const Action<int>? none = null;
                        return none == Changed;
                    }

                    public void Raise(int value) => Changed?.Invoke(Read(value));

                    public void SubscribeOwn() => Changed += GetHandlerReceiver().Record;

                    public void UnsubscribeOwn() => Changed -= GetHandlerReceiver().Record;

                    public void SubscribeThroughEventReceiver(Action<int> handler) => GetEventReceiver().Changed += handler;

                    public void UnsubscribeThroughEventReceiver(Action<int> handler) => GetEventReceiver().Changed -= handler;

                    public void SubscribeValue(Func<int> handler) => ValueRequested += handler;

                    public int? ReadValue() => ValueRequested?.Invoke();

                    private int Read(int value)
                    {
                        ArgumentReads++;
                        return value;
                    }

                    private Emitter GetHandlerReceiver()
                    {
                        HandlerReceiverReads++;
                        return this;
                    }

                    private Emitter GetEventReceiver()
                    {
                        EventReceiverReads++;
                        return this;
                    }

                    private void Record(int value) => Trace += $"own:{value};";
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "#$event_store_", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "$event_add_", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "$event_remove_", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "$event_snapshot_", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, ".slice()", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains(".bind(", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-event-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "events.mjs");
            var testPath = Path.Combine(root, "events.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Emitter, Subscribe, Unsubscribe } from "./events.mjs";

                function assert(condition, message) {
                  if (!condition)
                    throw new Error(message);
                }

                globalThis.__jazorTest("field-like events retain multicast and snapshot semantics", () => {
                  const empty = new Emitter();
                  assert(empty.IsMissingOn(null) && empty.IsMissingOn(empty), "a missing receiver and an empty event must both yield null");
                  assert(!empty.HasHandlers(), "new event should compare equal to null");
                  assert(empty.IsEmptyByEquality(), "binary event null comparison did not preserve empty state");
                  assert(!empty.IsNonEmptyByInequality(), "binary event inequality did not preserve empty state");
                  assert(empty.IsEmptyByReversedEquality(), "reversed binary event null comparison did not preserve empty state");
                  assert(empty.IsEmptyByConvertedEquality(), "converted binary event null comparison did not preserve empty state");
                  assert(empty.IsEmptyByTypedDefault() && empty.EventReceiverReads === 1, "typed default must match an empty event after one receiver read");
                  assert(!empty.HasSnapshot(), "empty snapshot must equal target-typed default");
                  assert(empty.IsEmptyByNullConstant(), "empty event must equal the delegate constant");
                  assert(empty.IsMissingThroughGeneric(), "generic delegate null check must match an empty event");
                  empty.Raise(1);
                  assert(empty.ArgumentReads === 0, "conditional raise evaluated arguments without subscribers");

                  assert(empty.ReadValue() == null, "empty value-returning event should preserve conditional missing value");
                  empty.SubscribeValue(() => 2);
                  empty.SubscribeValue(() => 7);
                  assert(empty.ReadValue() === 7, "value-returning event did not return the final handler result");

                  const receiverHandler = () => {};
                  empty.SubscribeThroughEventReceiver(receiverHandler);
                  assert(empty.EventReceiverReads === 2, "event receiver was not evaluated exactly once during subscription");
                  empty.UnsubscribeThroughEventReceiver(receiverHandler);
                  assert(empty.EventReceiverReads === 3, "event receiver was not evaluated exactly once during removal");

                  empty.SubscribeOwn();
                  empty.SubscribeOwn();
                  assert(empty.HandlerReceiverReads === 2, "method-group receiver was not evaluated exactly once per subscription");
                  assert(empty.HasHandlers(), "subscribed event should compare non-null");
                  assert(!empty.IsEmptyByEquality(), "binary event null comparison did not preserve non-empty state");
                  assert(empty.IsNonEmptyByInequality(), "binary event inequality did not preserve non-empty state");
                  assert(!empty.IsEmptyByReversedEquality(), "reversed binary event null comparison did not preserve non-empty state");
                  assert(!empty.IsEmptyByConvertedEquality(), "converted binary event null comparison did not preserve non-empty state");
                  assert(!empty.IsEmptyByTypedDefault() && empty.EventReceiverReads === 4, "typed default must differ from a populated event after one receiver read");
                  assert(empty.HasSnapshot(), "populated snapshot must differ from target-typed default");
                  assert(!empty.IsEmptyByNullConstant(), "populated event must differ from the delegate constant");
                  assert(!empty.IsMissingThroughGeneric(), "generic delegate null check must distinguish a populated event");
                  assert(!empty.IsMissingOn(empty), "conditional event read must preserve a populated snapshot");
                  empty.Raise(3);
                  assert(empty.Trace === "own:3;own:3;", "duplicate subscriptions did not retain order");

                  empty.UnsubscribeOwn();
                  assert(empty.HandlerReceiverReads === 3, "method-group receiver was not evaluated exactly once during removal");
                  empty.Raise(4);
                  assert(empty.Trace === "own:3;own:3;own:4;", "removal did not remove the last matching method group");

                  empty.UnsubscribeOwn();
                  const readsBeforeEmptyRaise = empty.ArgumentReads;
                  empty.Raise(5);
                  assert(empty.ArgumentReads === readsBeforeEmptyRaise, "last removal did not restore conditional argument short-circuiting");
                  assert(!empty.HasHandlers(), "event should compare null after its final subscriber is removed");
                  assert(empty.IsEmptyByEquality(), "binary event null comparison did not restore empty state");
                  assert(!empty.IsNonEmptyByInequality(), "binary event inequality did not restore empty state");
                  assert(empty.IsEmptyByReversedEquality(), "reversed binary event null comparison did not restore empty state");
                  assert(empty.IsEmptyByConvertedEquality(), "converted binary event null comparison did not restore empty state");

                  const duplicate = new Emitter();
                  const duplicateTrace = [];
                  const duplicateHandler = value => duplicateTrace.push(value);
                  Subscribe(duplicate, duplicateHandler);
                  Subscribe(duplicate, duplicateHandler);
                  Unsubscribe(duplicate, duplicateHandler);
                  duplicate.Raise(6);
                  assert(duplicateTrace.join(",") === "6", "delegate-variable removal did not remove only the last matching subscription");

                  const mutating = new Emitter();
                  const order = [];
                  const second = value => order.push(`second:${value}`);
                  const first = value => {
                    order.push(`first:${value}`);
                    Unsubscribe(mutating, second);
                  };
                  Subscribe(mutating, first);
                  Subscribe(mutating, second);
                  mutating.Raise(8);
                  assert(order.join(",") === "first:8,second:8", "subscription mutation changed the active invocation snapshot");
                  mutating.Raise(9);
                  assert(order.join(",") === "first:8,second:8,first:9", "removal was not visible to the next invocation snapshot");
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
    [DataRow("Delegate? first = Changed; Delegate? second = other.Changed;", "first == second")]
    [DataRow("static bool Same<T>(T? first, T? second) where T : Delegate => first == second;", "Same(Changed, other.Changed)", "first == second")]
    public void ConvertRuntimeClass_FieldLikeEventDelegateEquality_RejectsErasedDelegateTypes(
        string setup, string comparison, string? expectedSource = null)
    {
        const string scenarioId = "ast-converter-runtime-class.field-like-event-delegate-equality-rejected";
        var fixture = CompileModule(
            $$"""
            using System;

            public static class TestModule
            {
                public sealed class Widget
                {
                    public event Action? Changed;
                    private void Record() { }

                    public bool Matches(Action handler, Widget other)
                    {
                        {{setup}}
                        return {{comparison}};
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var exception = Assert.ThrowsExactly<OperationTransformationException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);

        StringAssert.Contains(exception.Message, "invocation list", StringComparison.OrdinalIgnoreCase, scenarioId);
        var location = exception.SourceLocation;
        Assert.AreEqual(expectedSource ?? comparison, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public void EventLowering_RejectsWritableDelegateSignatures()
    {
        var cases = new[]
        {
            (
                Id: "event-lowering.ref-delegate",
                Source: """
                    public delegate void RefHandler(ref int value);
                    public static class TestModule { public sealed class Widget { public event RefHandler? Changed; } }
                    """,
                TypeName: "Widget",
                EventName: "Changed",
                Fragment: "by-reference parameters"),
            (
                Id: "event-lowering.ref-return-delegate",
                Source: """
                    public delegate ref int RefReturnHandler();
                    public static class TestModule { public sealed class Widget { public event RefReturnHandler? Changed; } }
                    """,
                TypeName: "Widget",
                EventName: "Changed",
                Fragment: "by-reference returns")
        };

        foreach (var testCase in cases)
        {
            var fixture = CompileModule(testCase.Source, testCase.Id);
            var type = fixture.GetType(testCase.TypeName);
            var @event = type.GetMembers(testCase.EventName).OfType<IEventSymbol>().Single();
            var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

            Assert.IsFalse(EventLowering.IsSupportedEvent(@event, out var reason), testCase.Id);
            StringAssert.Contains(reason, testCase.Fragment, StringComparison.Ordinal, testCase.Id);
            var exception = Assert.ThrowsExactly<SymbolTransformationException>(
                () => converter.ConvertRuntimeClass(type),
                testCase.Id);
            Assert.AreEqual(@event.Locations[0], exception.SourceLocation);
            StringAssert.Contains(exception.Message, testCase.Fragment, StringComparison.Ordinal, testCase.Id);
            var invokeException = Assert.ThrowsExactly<SymbolTransformationException>(
                () => EventLowering.GetInvokeMethod(@event),
                testCase.Id);
            StringAssert.Contains(invokeException.Message, testCase.Fragment, StringComparison.Ordinal, testCase.Id);
        }
    }

    [TestMethod]
    public void EventLowering_RejectsValueTypeEventStorage()
    {
        const string scenarioId = "event-lowering.value-type";
        var fixture = CompileModule(
            """
            using System;
            public static class TestModule { public struct ValueEmitter { public event Action? Changed; } }
            """,
            scenarioId);
        var type = fixture.GetType("ValueEmitter");
        var @event = type.GetMembers("Changed").OfType<IEventSymbol>().Single();

        Assert.IsFalse(EventLowering.IsSupportedEvent(@event, out var reason), scenarioId);
        StringAssert.Contains(reason, "runtime member classes", StringComparison.Ordinal, scenarioId);
    }

    [TestMethod]
    public async Task ConvertModule_FieldLikeEvent_StaticAndLocalMethodGroupsUseSourceBoundCallbacks()
    {
        const string scenarioId = "ast-converter-runtime-class.event-static-and-local-method-groups";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public static void RecordStatic(int value)
                {
                }

                public sealed class Emitter
                {
                    public event Action<int>? Changed;

                    public string Trace { get; private set; } = "";

                    public void Raise(int value) => Changed?.Invoke(value);

                    public void SubscribeStatic() => Changed += TestModule.RecordStatic;

                    public void UnsubscribeStatic() => Changed -= TestModule.RecordStatic;

                    public void ExerciseCapturedLocal()
                    {
                        void RecordLocal(int value) => Trace += value + ";";

                        Changed += RecordLocal;
                        Raise(3);
                        Changed -= RecordLocal;
                        Raise(4);
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "RecordStatic", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "RecordLocal", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains(".bind(", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-event-local-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "local-events.mjs");
            var testPath = Path.Combine(root, "local-events.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { Emitter } from "./local-events.mjs";

                globalThis.__jazorTest("capturing local event handlers retain their receiver and removal identity", () => {
                  const emitter = new Emitter();
                  emitter.ExerciseCapturedLocal();
                  if (emitter.Trace !== "3;")
                    throw new Error(`capturing local event handler trace was ${emitter.Trace}`);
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
    public async Task ConvertModule_FieldLikeEvent_BaseMethodGroupRetainsBaseReceiver()
    {
        const string scenarioId = "ast-converter-runtime-class.event-base-method-group";
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public class BaseEmitter
                {
                    public event Action<int>? Changed;

                    public string Trace { get; private set; } = "";

                    public void Raise(int value) => Changed?.Invoke(value);

                    protected void Record(int value) => Trace += value + ";";
                }

                public sealed class DerivedEmitter : BaseEmitter
                {
                    public void SubscribeBase() => Changed += base.Record;

                    public void UnsubscribeBase() => Changed -= base.Record;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "super.Record", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-event-base-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "base-events.mjs");
            var testPath = Path.Combine(root, "base-events.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { DerivedEmitter } from "./base-events.mjs";

                globalThis.__jazorTest("base method groups preserve their original receiver", () => {
                  const emitter = new DerivedEmitter();
                  emitter.SubscribeBase();
                  emitter.Raise(7);
                  if (emitter.Trace !== "7;")
                    throw new Error("base method group did not run against the derived instance");
                  emitter.UnsubscribeBase();
                  emitter.Raise(8);
                  if (emitter.Trace !== "7;")
                    throw new Error("base method group removal did not use the same receiver identity");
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
    public async Task ConvertModule_HostMethodGroupEvents_PreserveCallbackAndReceiverIdentity()
    {
        var fixture = CompileModule("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class EventHost
            {
                [ECMAScriptName("tick")] public static extern void Tick(int value);
                [ECMAScript("./sink.mjs"), ECMAScriptName("record")] public static extern void Record(int value);
                [ECMAScript("./sink.mjs"), ECMAScriptName("record"), ECMAScriptInline("record(__arg1 + 10)")]
                public static extern void Adapt(int value);
            }
            [ECMAScript]
            public sealed class Listener
            {
                [ECMAScriptName("on-value")] public extern void Read(int value);
            }
            public static class TestModule
            {
                public sealed class Emitter
                {
                    public event Action<int>? Changed;
                    public void Raise(int value) => Changed?.Invoke(value);
                    public void AddStatic() { Changed += EventHost.Tick; Changed += EventHost.Record; }
                    public void RemoveStatic() { Changed -= EventHost.Tick; Changed -= EventHost.Record; }
                    public void AddImport() => Changed += EventHost.Record;
                    public bool SameImport() { Action<int> saved = EventHost.Record; return Changed == saved; }
                    public bool SameAliasedInstance(Listener first, Listener second)
                    {
                        Action<int> saved = first.Read;
                        return saved == (Action<int>)second.Read;
                    }
                    public bool SameAliasedStatic()
                    {
                        Action<int> saved = EventHost.Tick;
                        return saved == (Action<int>)EventHost.Tick;
                    }
                    public void RemoveSavedImport() { Action<int> saved = EventHost.Record; Changed -= saved; }
                    public void Add(Func<Emitter> target, Func<Listener> receiver) => target().Changed += receiver().Read;
                    public void Remove(Func<Emitter> target, Func<Listener> receiver) => target().Changed -= receiver().Read;
                    public void AddAdapted() => Changed += _adapted;
                    public void RemoveAdapted() => Changed -= _adapted;
                    private Action<int> _adapted = value => EventHost.Adapt(value);
                }
            }
            """, "host-event-method-groups",
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var module = await new AstConverter(fixture.Module, fixture.SemanticModel).Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript());
        var root = RepositoryTemp.CreateDirectory("host-event-method-groups-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "events.mjs"), script);
            await File.WriteAllTextAsync(Path.Combine(root, "sink.mjs"),
                """
                export function record(value) {
                    if (this !== undefined) throw new Error("named imports must be called without a receiver");
                    globalThis.trace.push("import:" + value);
                }
                """);
            var testPath = Path.Combine(root, "events.test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import assert from "node:assert/strict";
                import { Emitter } from "./events.mjs";
                globalThis.__jazorTest("host event handlers preserve callback, receiver and evaluation order", () => {
                    globalThis.trace = [];
                    globalThis.EventHost = { tick(value) { assert.equal(this, EventHost); trace.push("static:" + value); } };
                    class Listener {
                        constructor(id) { this.id = id; }
                        ["on-value"](value) { trace.push(this.id + ":" + value); }
                    }
                    const emitter = new Emitter();
                    const a = new Listener("a"), b = new Listener("b");
                    const order = [];
                    const target = () => { order.push("event"); return emitter; };
                    const receiver = value => () => { order.push(value.id); return value; };
                    emitter.AddStatic();
                    emitter.Add(target, receiver(a));
                    emitter.Add(target, receiver(b));
                    emitter.Add(target, receiver(a));
                    emitter.AddAdapted();
                    emitter.Raise(1);
                    assert.deepEqual(trace.splice(0), ["static:1", "import:1", "a:1", "b:1", "a:1", "import:11"]);
                    emitter.RemoveStatic();
                    emitter.Remove(target, receiver(a));
                    emitter.RemoveAdapted();
                    emitter.Raise(2);
                    assert.deepEqual(trace, ["a:2", "b:2"]);
                    assert.deepEqual(order, ["event", "a", "event", "b", "event", "a", "event", "a"]);
                    const imported = new Emitter();
                    imported.AddImport();
                    assert.equal(imported.SameImport(), true);
                    assert.equal(imported.SameAliasedStatic(), true);
                    assert.equal(imported.SameAliasedInstance(a, a), true);
                    assert.equal(imported.SameAliasedInstance(a, b), false);
                    imported.RemoveSavedImport();
                    imported.Raise(3);
                    assert.deepEqual(trace, ["a:2", "b:2"]);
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
    [DataRow("[ECMAScriptInline(\"transform(__arg1)\")] public static extern void Adapt(int value);", "Action<int>", "Host.Adapt")]
    [DataRow("[ECMAScriptFixedBooleanArgument(0, true)] public extern void Adapt(int value);", "Action<int>", "host.Adapt")]
    [DataRow("public extern void Adapt(params int[] values);", "Action<int[]>", "host.Adapt")]
    public void ConvertRuntimeClass_HostMethodGroupEvents_RejectCallAdaptersAtTheMethodGroup(
        string method, string handlerType, string methodGroup)
    {
        var fixture = CompileModule($$"""
            using System;
            using ECMAScript;
            [ECMAScript] public sealed class Host { {{method}} }
            public static class TestModule
            {
                public sealed class Emitter
                {
                    public event {{handlerType}}? Changed;
                    public void Attach(Host host) => Changed += {{methodGroup}};
                }
            }
            """, "host-event-call-adapter",
            MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location));
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        var error = Assert.ThrowsExactly<OperationTransformationException>(() => converter.ConvertRuntimeClass(fixture.GetType("Emitter")));
        Assert.Contains("Store a forwarding lambda", error.Message);
        Assert.AreEqual(methodGroup, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public void ConvertRuntimeClass_FieldLikeEvent_RejectsExternalMethodGroups()
    {
        var cases = new[]
        {
            (
                Id: "ast-converter-runtime-class.event-external-method-group-rejected",
                Source: """
                    using System;
                    public static class TestModule { public sealed class Widget { public event Action<int>? Changed; public void Subscribe() => Changed += Console.WriteLine; } }
                    """,
                Fragment: "Static method-group handler"),
            (
                Id: "ast-converter-runtime-class.event-external-instance-method-group-rejected",
                Source: """
                    using System;
                    [ECMAScript.ECMAScript] public sealed class ExternalHandler { public void Record(int value) { } }
                    public static class TestModule { public sealed class Widget { public event Action<int>? Changed; public void Subscribe(ExternalHandler handler) => Changed += handler.Record; } }
                    """,
                Fragment: "Instance method-group handler")
        };

        foreach (var testCase in cases)
        {
            var fixture = CompileModule(testCase.Source, testCase.Id);
            var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
            var exception = Assert.ThrowsExactly<OperationTransformationException>(
                () => converter.ConvertRuntimeClass(fixture.GetType("Widget")),
                testCase.Id);
            StringAssert.Contains(exception.Message, testCase.Fragment, StringComparison.Ordinal, testCase.Id);
        }
    }

    [TestMethod]
    [DataRow("string", "\"event: \" + Changed", "Only comparisons with null")]
    public void ConvertModule_FieldLikeEvent_RejectsUnsupportedBinaryOperator(string resultType, string expression, string reason)
    {
        const string scenarioId = "ast-converter-runtime-class.event-invalid-binary-expression-rejected";
        var fixture = CompileModule(
            $$"""
            using System;
            public static class TestModule
            {
                public sealed class Widget
                {
                    public event Action? Changed;
                    public {{resultType}} Run(Action handler) => {{expression}};
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var exception = Assert.ThrowsExactly<OperationTransformationException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);
        StringAssert.Contains(exception.Message, reason, StringComparison.Ordinal, scenarioId);
        Assert.AreEqual(expression, exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public void ConvertRuntimeClass_NestedDelegate_ErasesDeclarationAndPreservesCall()
    {
        const string scenarioId = "ast-converter-runtime-class.nested-delegate";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Widget
                {
                    public delegate void Changed();
                    public void Notify(Changed callback) => callback();
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var script = converter.ConvertRuntimeClass(fixture.GetType("Widget")).ToKnRECMAScript();

        StringAssert.Contains(script, "class Widget", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "Notify(callback)", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "callback();", StringComparison.Ordinal, scenarioId);
        Assert.DoesNotContain("Changed", script, StringComparison.Ordinal, scenarioId);
    }

    [TestMethod]
    public void ConvertRuntimeClass_MemberFilter_ExcludesFilteredMethod()
    {
        const string scenarioId = "ast-converter-runtime-class.member-filter";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class Widget
                {
                    public int Keep() => 1;

                    public int Skip() => 2;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(
            fixture.Module,
            fixture.SemanticModel,
            new AstConverterOptions(
                AstConverterProfile.Standard,
                MemberFilter: static symbol => symbol.Name != "Skip"));

        var declaration = converter.ConvertRuntimeClass(fixture.GetType("Widget"));
        var script = declaration.ToKnRECMAScript();

        StringAssert.Contains(script, "Keep()", StringComparison.Ordinal, scenarioId);
        Assert.IsFalse(script.Contains("skip()", StringComparison.Ordinal), scenarioId);
        _ = new Parser().ParseScript(script);
    }

    [TestMethod]
    [DataRow("ref readonly int value", "ref readonly", "value", "")]
    [DataRow("params System.ReadOnlySpan<int> values", "non-array params", "values", "")]
    public void ConvertRuntimeClass_OverloadedConstructorWithUnsupportedDispatchParameter_DiagnosesAuthoredParameter(
        string parameter,
        string parameterKind,
        string parameterName,
        string body)
    {
        var scenarioId = $"ast-converter-runtime-class.overload-{parameterName}-rejected";
        var fixture = CompileModule(
            $$"""
            public static class TestModule
            {
                public sealed class Widget
                {
                    public Widget()
                    {
                    }

                    public Widget({{parameter}})
                    {
                        {{body}}
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var exception = Assert.ThrowsExactly<SyntaxNodeTransformationException>(
            () => converter.ConvertRuntimeClass(fixture.GetType("Widget")),
            scenarioId);

        Assert.AreEqual(SyntaxKind.Parameter, exception.Kind, scenarioId);
        StringAssert.Contains(exception.Message, "Constructor overload dispatch for 'Widget'", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(exception.Message, $"{parameterKind} parameter '{parameterName}'", StringComparison.Ordinal, scenarioId);
        Assert.AreEqual(parameter, exception.SourceLocation.SourceTree!.GetText().ToString(exception.SourceLocation.SourceSpan), scenarioId);
    }

    [TestMethod]
    public async Task ConvertModule_NullPatternTreatsUndefinedAsMissingValue()
    {
        const string scenarioId = "ast-converter-runtime-class.null-pattern-undefined";
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public sealed class NullMatcher
                {
                    public bool IsMissing(string? value) => value is null;

                    public bool HasValue(string? value) => value is not null;
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "value == null", StringComparison.Ordinal, scenarioId);
        StringAssert.Contains(script, "!(value == null)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-null-pattern-undefined-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "null-matcher.mjs");
            var testPath = Path.Combine(root, "null-matcher.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { NullMatcher } from "./null-matcher.mjs";

                globalThis.__jazorTest("null patterns treat an omitted host value as missing", () => {
                  const matcher = new NullMatcher();
                  const cases = [
                    [undefined, true, false],
                    [null, true, false],
                    ["present", false, true]
                  ];

                  for (const [value, missing, HasValue] of cases) {
                    if (matcher.IsMissing(value) !== missing || matcher.HasValue(value) !== HasValue)
                      throw new Error(`unexpected null-pattern result for ${String(value)}`);
                  }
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
    public async Task ConvertModule_DictionaryForEachDeconstruction_UsesMapEntryProtocolOnNodeApi()
    {
        const string scenarioId = "ast-converter-runtime-class.dictionary-foreach-deconstruction";
        var fixture = CompileModule(
            """
            using System.Collections.Generic;

            public static class TestModule
            {
                public sealed class ReleaseQueue
                {
                    public int SumDeployable(Dictionary<string, int> stages)
                    {
                        var total = 0;
                        foreach (var (name, pending) in stages)
                        {
                            if (name != "queued" || pending <= 0)
                                continue;

                            total += pending;
                        }

                        return total;
                    }
                }
            }
            """,
            scenarioId);
        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);

        var module = await converter.Convert();
        var script = module?.ToKnRECMAScript();

        Assert.IsNotNull(script, scenarioId);
        StringAssert.Contains(script, "for (let [name, pending] of stages)", StringComparison.Ordinal, scenarioId);
        _ = new Parser().ParseModule(script);

        var root = Path.Combine(
            RepositoryTemp.Root,
            "jazor-runtime-class-dictionary-foreach-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var modulePath = Path.Combine(root, "release-queue.mjs");
            var testPath = Path.Combine(root, "release-queue.test.mjs");
            await File.WriteAllTextAsync(
                modulePath,
                script,
                new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                testPath,
                """
                import { ReleaseQueue } from "./release-queue.mjs";

                globalThis.__jazorTest("dictionary foreach deconstruction consumes JavaScript Map entries", () => {
                  const queue = new ReleaseQueue();
                  const stages = new Map([
                    ["queued", 2],
                    ["deployed", 9],
                    ["paused", 0]
                  ]);
                  const total = queue.SumDeployable(stages);
                  if (total !== 2)
                    throw new Error(`expected only the queued Map entry, got ${total}`);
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
    public async Task ConvertModule_EnumInterpolation_MatchesClrOnNodeApi()
    {
        const string scenarioId = "ast-converter-module.enum-interpolation";
        var fixture = CompileModule(
            """
            #nullable enable
            using System;

            public static class TestModule
            {
                private enum State : byte { Ready = 1, Busy = 2 }
                private enum Alias : byte { First = 1, Second = First }
                [Flags]
                private enum Access : sbyte { None = 0, Read = 1, Write = 2, ReadWrite = 3, Share = 4, High = -128 }
                [Flags]
                private enum Wide : ulong { Low = 1, Adjacent = 0x0020000000000001UL, High = 0x8000000000000000UL }
                private enum SignedWide : long { Low = 1 }
                private enum SignedShort : short { Low = 1 }
                private enum UnsignedShort : ushort { Low = 1 }
                [Flags]
                private enum UnsignedWord : uint { Low = 1, High = 0x80000000U }
                private enum SignedWord : int { Low = 1 }

                private static int _trace;

                private static Access? Next(int digit, Access? value)
                {
                    _trace = _trace * 10 + digit;
                    return value;
                }

                private static string FormatState(State value) => $"{value}|{value:g}|{value:F}|{value:f}|{value:D}|{value:x}";
                private static string FormatAccess(Access value) => $"{value}|{value:G}|{value:f}|{value:d}|{value:X}";
                private static string FormatWide(Wide value) => $"{value}|{value:d}|{value:x}";

                public static string FormatAlias() => $"{Alias.First}";

                public static string[] Run()
                {
                    _trace = 0;
                    string evaluation = $"[{Next(1, Access.Read),6:g}]|[{Next(2, null),-3:X}]|[{Next(3, Access.Share),-7:F}]|{_trace}";
                    SignedWide signedWide = (SignedWide)long.MinValue;
                    SignedShort signedShort = (SignedShort)(-2);
                    UnsignedShort unsignedShort = (UnsignedShort)65534;
                    UnsignedWord unsignedWord = UnsignedWord.High | UnsignedWord.Low;
                    SignedWord signedWord = (SignedWord)(-2);
                    return [
                        FormatState(State.Ready), FormatState((State)0), FormatState((State)3), FormatState((State)255),
                        FormatAccess(Access.None), FormatAccess(Access.ReadWrite), FormatAccess(Access.ReadWrite | Access.Share),
                        FormatAccess(Access.High | Access.ReadWrite), FormatAccess(Access.High | (Access)8),
                        FormatWide(Wide.Adjacent), FormatWide(Wide.High | Wide.Adjacent),
                        FormatWide((Wide)0x0020000000000000UL), FormatWide((Wide)ulong.MaxValue),
                        $"{signedWide:G}|{signedWide:d}|{signedWide:X}",
                        $"{signedShort:D}|{signedShort:x}|{unsignedShort:d}|{unsignedShort:X}",
                        $"{unsignedWord:G}|{unsignedWord:D}|{unsignedWord:x}|{signedWord:d}|{signedWord:X}",
                        evaluation, $"[{(Access?)null,4:G}]"
                    ];
                }
            }
            """,
            scenarioId);

        using var assembly = new MemoryStream();
        var emit = fixture.SemanticModel.Compilation.Emit(assembly);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        assembly.Position = 0;
        var loadContext = new System.Runtime.Loader.AssemblyLoadContext(scenarioId, isCollectible: true);
        string[] expected;
        try
        {
            var run = loadContext.LoadFromStream(assembly).GetType("TestModule")!.GetMethod("Run")!;
            expected = (string[])run.Invoke(null, null)!;
        }
        finally
        {
            loadContext.Unload();
        }

        var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.Contains("clr/System/EnumText.js", converter.ProjectSourceImportKeys);
        Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript());

        var root = RepositoryTemp.CreateDirectory("jazor-enum-interpolation-");
        try
        {
            await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(root);
            await File.WriteAllTextAsync(Path.Combine(root, "scenario.mjs"), script);
            var testPath = Path.Combine(root, "scenario.test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import assert from "node:assert/strict";
                import { FormatAlias, Run } from "./scenario.mjs";

                globalThis.__jazorTest("enum interpolation matches CLR formatting and evaluation order", () => {
                    assert.deepEqual(Run(), {{System.Text.Json.JsonSerializer.Serialize(expected)}});
                    // CLR permits either name when two members share one underlying value.
                    assert.match(FormatAlias(), /^(First|Second)$/);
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

    private static (RuntimeClassFixture Fixture, int[] Expected) ExtensionBlockMethods_BindOverloadsAndCaptureReceiver()
    {
        var fixture = CompileModule(
            """
            using System;
            using Helpers;

            public sealed class Box<T>
            {
                public int Data;
            }

            public static class TestModule
            {
                private static int trace;
                private static Box<int> Receiver() { trace = trace * 10 + 1; return new Box<int> { Data = trace }; }
                private static int Arg(int digit) { trace = trace * 10 + digit; return digit; }

                public static int[] Run()
                {
                    trace = 0;
                    int ordered = Receiver().Read(second: Arg(2), first: Arg(3));
                    Box<int> box = new() { Data = 8 };
                    Box<int> missing = null;
                    int? absent = missing?.Read(second: Arg(4), first: Arg(5));
                    Func<int> classic = box.Classic;
                    Func<string, int> projected = box.Read;
                    Func<Box<int>, string, int> unbound = BoxExtensions.Read;
                    Func<string, int> MakeProjected() => Receiver().Read;
                    Func<string, int> firstProjected = MakeProjected();
                    Func<string, int> secondProjected = MakeProjected();
                    box = new() { Data = 10 };
                    Func<int> MakeClassic() => Receiver().Classic;
                    Func<int> firstClassic = MakeClassic();
                    Func<int> secondClassic = MakeClassic();
                    return [ordered, trace, box.Read(""), BoxExtensions.Read(box, ""), box.Capture()(), box.Classic(), box.UseGeneric(10),
                        absent ?? -1, classic(), firstClassic(), secondClassic(), projected(""), unbound(box, ""), firstProjected(""), secondProjected("")];
                }
            }

            namespace Helpers
            {
                public static class BoxExtensions
                {
                    extension<T>(Box<T> box)
                    {
                        public int Read(int first, int second) => first * 10 + second;
                        public int Read(string unused) => box.Data;
                        public TResult UseGeneric<TResult>(TResult value) => value;
                        public Func<int> Capture() => () => box.Data;
                    }

                    public static int Classic(this Box<int> box) => box.Data + 1;
                }
            }
            """,
            "extension-block-methods");
        return (fixture, [32, 1231111, 10, 10, 10, 11, 10, -1, 9, 123112, 1231112, 8, 10, 1231, 12311]);
    }

    private static (RuntimeClassFixture Fixture, int[] Expected) ExtensionBlockProperties_PreserveReadWriteOrderAndResults()
    {
        var fixture = CompileModule(
            """
            public sealed class Box<T>
            {
                public int Data;
                public int Trace;
            }

            public static class TestModule
            {
                private static Box<int> box = new();
                private static Box<int> Receiver() { box.Trace = box.Trace * 10 + 1; return box; }
                private static int Value() { box.Trace = box.Trace * 10 + 3; return 6; }

                public static int[] Run()
                {
                    box = new() { Data = 7 };
                    int assigned = Receiver().Projected = Value();
                    int updated = Receiver().Projected += Value();
                    int old = Receiver().Projected++;
                    int current = box.Projected;
                    Box<int> missing = null;
                    int? absent = missing?.Projected;
                    return [assigned, updated, old, current, box.Trace, absent ?? -1];
                }
            }

            public static class BoxExtensions
            {
                extension<T>(Box<T> box)
                {
                    public int Projected
                    {
                        get { box.Trace = box.Trace * 10 + 2; return box.Data; }
                        set { box.Trace = box.Trace * 10 + 4; box.Data = value; }
                    }
                }
            }
            """,
            "extension-block-properties");
        return (fixture, [6, 12, 12, 13, 527439354, -1]);
    }

    [TestMethod]
    public async Task ConvertModule_ExtensionBlockByReferenceReceiver_ReportsAuthoredParameter()
    {
        var fixture = CompileModule(
            """
            public static class TestModule
            {
                public static int Run(int value) => value.Change();
            }

            public static class Extensions
            {
                extension(ref int value)
                {
                    public int Change() => ++value;
                }
            }
            """,
            "extension-block-ref-receiver");
        var exception = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(
            () => new AstConverter(fixture.Module, fixture.SemanticModel).Convert());

        Assert.Contains("storage-location protocol", exception.Message, StringComparison.Ordinal);
        Assert.AreEqual("value", fixture.SemanticModel.SyntaxTree.GetText().ToString(exception.SourceLocation.SourceSpan));
        Assert.AreEqual(
            fixture.SemanticModel.SyntaxTree.GetRoot().DescendantNodes().OfType<ExtensionBlockDeclarationSyntax>()
                .Single().GetLocation().GetLineSpan().StartLinePosition.Line,
            exception.SourceLocation.GetLineSpan().StartLinePosition.Line);
    }

    private static (RuntimeClassFixture Fixture, int[] Expected) ExtensionDeconstruction_BindsOverloadAndEvaluatesTargetsBeforeReceiver()
    {
        var fixture = CompileModule(
            """
            using Helpers;

            public sealed class Pair
            {
                public int Value;
            }

            public static class TestModule
            {
                private static int trace;
                private static Pair Receiver()
                {
                    trace = trace * 10 + 2;
                    return new Pair { Value = 6 };
                }

                private static int Index()
                {
                    trace = trace * 10 + 1;
                    return 0;
                }

                public static int[] Run()
                {
                    trace = 0;
                    var ((x, y), z) = Receiver();
                    int[] values = [0];
                    int target;
                    ((values[Index()], target), _) = Receiver();
                    return [x, y, z, values[0], target, trace];
                }
            }

            namespace Helpers
            {
                public static class Deconstructors
                {
                    public static void Deconstruct(this Pair pair, out (int, int) xy, out int z)
                    {
                        xy = (pair.Value, 7);
                        z = 8;
                    }

                    public static void Deconstruct(this Pair pair, out int x, out int y, out int z)
                    {
                        x = -1;
                        y = -1;
                        z = -1;
                    }
                }
            }
            """,
            "extension-deconstruction-assignment");
        return (fixture, [6, 7, 8, 6, 7, 212]);
    }

    private static (RuntimeClassFixture Fixture, int[] Expected) ExtensionBlockDeconstruct_BindsImplicitCallsInAssignmentAndForeach()
    {
        var fixture = CompileModule(
            """
            using Helpers;

            public sealed class Pair
            {
                public int Value;
            }

            public static class TestModule
            {
                public static int[] Run()
                {
                    Pair pair = new() { Value = 6 };
                    var (x, y) = pair;
                    int total = 0;
                    foreach (var (a, b) in new[] { pair, pair })
                        total += a + b;
                    return [x, y, total];
                }
            }

            namespace Helpers
            {
                public static class Deconstructors
                {
                    extension(Pair pair)
                    {
                        public void Deconstruct(out int x, out int y)
                        {
                            x = pair.Value;
                            y = 8;
                        }
                    }
                }
            }
            """,
            "extension-block-deconstruction");
        return (fixture, [6, 8, 28]);
    }

    private static (RuntimeClassFixture Fixture, int[] Expected) CustomForeachDeconstruction_PreservesClosuresDiscardsAndExceptions()
    {
        var fixture = CompileModule(
            """
            using System;

            public static class TestModule
            {
                public sealed class Inner
                {
                    public int Value;
                    public void Deconstruct(out int first, out int second)
                    {
                        first = Value;
                        second = Value + 1;
                    }
                }

                public sealed class Outer
                {
                    public int Value;
                    public int Calls;
                    public void Deconstruct(out Inner inner, out int last)
                    {
                        Calls++;
                        if (Value < 0)
                            throw new Exception("deconstruct");
                        inner = new Inner { Value = Value };
                        last = Value + 2;
                    }
                }

                public static int[] Run()
                {
                    Outer first = new() { Value = 2 };
                    Outer second = new() { Value = 5 };
                    Outer failing = new() { Value = -1 };
                    Func<int>[] read = [() => 0, () => 0];
                    int index = 0;
                    foreach (var ((value, _), tail) in new[] { first, second })
                        read[index++] = () => value + tail;

                    foreach (Outer item in new[] { first, second })
                    {
                        var ((value, _), tail) = item;
                        if (value + tail != read[index - 2]())
                            return [-1];
                        index++;
                    }

                    int body = 0;
                    try
                    {
                        foreach (var (_, _) in new[] { first, failing, second })
                            body++;
                    }
                    catch
                    {
                        body += 10;
                    }

                    return [read[0](), read[1](), first.Calls, second.Calls, failing.Calls, body];
                }
            }
            """,
            "custom-foreach-deconstruction");
        return (fixture, [6, 12, 3, 2, 1, 11]);
    }

    [TestMethod]
    public async Task ConvertModule_SourceExtensionAndDeconstruction_ExecuteBoundProtocols()
    {
        var scenarios = new (string Name, (RuntimeClassFixture Fixture, int[] Expected) Data)[]
        {
            (nameof(ExtensionBlockMethods_BindOverloadsAndCaptureReceiver), ExtensionBlockMethods_BindOverloadsAndCaptureReceiver()),
            (nameof(ExtensionBlockProperties_PreserveReadWriteOrderAndResults), ExtensionBlockProperties_PreserveReadWriteOrderAndResults()),
            (nameof(ExtensionDeconstruction_BindsOverloadAndEvaluatesTargetsBeforeReceiver), ExtensionDeconstruction_BindsOverloadAndEvaluatesTargetsBeforeReceiver()),
            (nameof(ExtensionBlockDeconstruct_BindsImplicitCallsInAssignmentAndForeach), ExtensionBlockDeconstruct_BindsImplicitCallsInAssignmentAndForeach()),
            (nameof(CustomForeachDeconstruction_PreservesClosuresDiscardsAndExceptions), CustomForeachDeconstruction_PreservesClosuresDiscardsAndExceptions()),
        };

        var root = RepositoryTemp.CreateDirectory("jazor-source-extension-");
        try
        {
            var testPath = Path.Combine(root, "runtime.test.mjs");
            var tests = new List<string>();
            foreach (var (name, (fixture, expected)) in scenarios)
            {
                var converter = new AstConverter(fixture.Module, fixture.SemanticModel);
                var module = await converter.Convert();
                Assert.IsNotNull(module, name);
                var script = module.ToKnRECMAScript();
                Assert.AreEqual(script, (await new AstConverter(fixture.Module, fixture.SemanticModel).Convert())?.ToKnRECMAScript(), name);
                _ = new Parser().ParseModule(script);
                if (name == nameof(ExtensionBlockMethods_BindOverloadsAndCaptureReceiver))
                {
                    var artifact = module.ToKnRECMAScriptWithSourceMap("extensions.mjs", includeSourcesContent: false);
                    using var sourceMap = System.Text.Json.JsonDocument.Parse(artifact.SourceMapContent!);
                    var source = fixture.SemanticModel.SyntaxTree.GetText();
                    var segments = SourceMapTestHelpers.DecodeSegments(sourceMap.RootElement);
                    foreach (var snippet in new[] { "Receiver().Read(second:", "first * 10 + second", "() => box.Data" })
                    {
                        var start = source.ToString().IndexOf(snippet, StringComparison.Ordinal);
                        var sourceLine = source.Lines.GetLineFromPosition(start).LineNumber;
                        Assert.IsTrue(segments.Any(segment => segment.SourceLine == sourceLine), snippet);
                    }
                }
                await File.WriteAllTextAsync(Path.Combine(root, name + ".mjs"), script);

                tests.Add(
                    $$"""
                    import { Run as {{name}} } from "./{{name}}.mjs";
                    globalThis.__jazorTest("{{name}}", () => {
                        const actual = {{name}}();
                        const expected = {{System.Text.Json.JsonSerializer.Serialize(expected)}};
                        if (JSON.stringify(actual) !== JSON.stringify(expected))
                            throw new Error(`expected ${expected}, received ${actual}`);
                    });
                    """);
            }
            await File.WriteAllLinesAsync(testPath, tests);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static RuntimeClassFixture CompileModule(
        string source,
        string scenarioId,
        params MetadataReference[] additionalReferences)
    {
        var sourceTree = CSharpSyntaxTree.ParseText(
            source,
            TestMetadataReferences.PreviewParseOptions,
            path: "AstConverterRuntimeClassScenario.cs");
        var compilation = CSharpCompilation.Create(
            assemblyName: "AstConverterRuntimeClassScenarios_" + Guid.NewGuid().ToString("N"),
            syntaxTrees: [sourceTree],
            references: [.. TestMetadataReferences.Net11, .. additionalReferences],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.HasCount(
            0,
            errors,
            $"{scenarioId}:{Environment.NewLine}" +
            string.Join(Environment.NewLine, errors.Select(static error => error.ToString())));

        var semanticModel = compilation.GetSemanticModel(sourceTree);
        var module = sourceTree.GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Where(static declaration => declaration.Identifier.ValueText == "TestModule")
            .Select(declaration => semanticModel.GetDeclaredSymbol(declaration))
            .OfType<INamedTypeSymbol>()
            .Single();
        return new RuntimeClassFixture(module, semanticModel);
    }

    private sealed class PassiveStorageHost : SemanticWalkerHost;

    private sealed class ReactiveStorageHost : SemanticWalkerHost
    {
        public override Expression? RewriteAutoPropertyBackingFieldReceiver(IFieldSymbol field, Expression receiver)
            => field.AssociatedSymbol?.Name == "Reactive" ? new Identifier("reactiveState") : null;
    }

    private sealed record RuntimeClassFixture(
        INamedTypeSymbol Module,
        SemanticModel SemanticModel)
    {
        public INamedTypeSymbol GetType(string name)
            => Module.GetTypeMembers(name).Single();
    }
}
