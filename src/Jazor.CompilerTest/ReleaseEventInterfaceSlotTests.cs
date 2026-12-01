namespace Jazor.ComplierTest;

public sealed partial class AstConverterEventProtocolTests
{
    [TestMethod]
    public void EventInvokeSignature_RejectsReferenceReturnAtEventDeclaration()
    {
        var compilation = CompileSource("""
            public delegate ref int Handler();
            public sealed class Owner
            {
                public event Handler? Changed;
            }
            """, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner")!;
        var changed = (Microsoft.CodeAnalysis.IEventSymbol)owner.GetMembers("Changed").Single();

        var error = Assert.ThrowsExactly<SymbolTransformationException>(
            () => Jazor.Compiler.EventLowering.GetInvokeMethod(changed));

        Assert.Contains("must return the last handler's storage location", error.Message);
        Assert.AreEqual("Changed", tree.GetText().ToString(error.SourceLocation.SourceSpan));

        using var output = new MemoryStream();
        var emit = compilation.Emit(output);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var metadata = Microsoft.CodeAnalysis.MetadataReference.CreateFromImage(output.ToArray());
        var consumer = compilation.RemoveAllSyntaxTrees().AddReferences(metadata);
        var importedOwner = consumer.GetTypeByMetadataName("Owner")!;
        var imported = (Microsoft.CodeAnalysis.IEventSymbol)importedOwner.GetMembers("Changed").Single();

        var importedError = Assert.ThrowsExactly<SymbolTransformationException>(
            () => Jazor.Compiler.EventLowering.GetInvokeMethod(imported));
        Assert.Contains("must return the last handler's storage location", importedError.Message);
        Assert.AreEqual(Microsoft.CodeAnalysis.Location.None, importedError.SourceLocation);
    }

    [TestMethod]
    public Task Convert_AbstractEventReimplementation_ForwardsBothContractsToTheOverride()
        => RunScenarioAsync("""
            using System;
            using ECMAScript;

            public static class Owner
            {
                public interface IFirst { event Action Changed; }
                public interface ISecond { event Action Changed; }
                public abstract class Base : IFirst
                {
                    public abstract event Action Changed;
                }

                [ECMAScriptName("RuntimeSource")]
                public sealed class Source : Base, ISecond
                {
                    public override event Action Changed;
                    public static void Raise(Source source) => source.Changed?.Invoke();
                }

                public static Source Create() => new();
                public static void Add(IFirst source, Action handler) => source.Changed += handler;
                public static void Remove(ISecond source, Action handler) => source.Changed -= handler;
                public static void Raise(Source source) => Source.Raise(source);
            }
            """, """
            import assert from "node:assert/strict";
            import { Create, Add, Remove, Raise, RuntimeSource } from "./owner.mjs";
            globalThis.__jazorTest("separate interface slots forward to one overridden event", () => {
                const source = Create();
                assert.ok(source instanceof RuntimeSource);
                let calls = 0;
                const handler = () => calls++;
                Add(source, handler);
                Raise(source);
                Remove(source, handler);
                Raise(source);
                assert.equal(calls, 1);
            });
            """, ("Owner", "owner.mjs"));
    [TestMethod]
    public async Task Convert_GenericEventInterfaces_DiagnosesCollisionWithInheritedSlot()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public interface ISource<T> { event Action Changed; }

                public class Base : ISource<int>
                {
                    public event Action Changed;
                }

                public sealed class Derived : Base, ISource<string>
                {
                    public new event Action Changed;
                }
            }
            """;
        var compilation = CompileSource(source, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner")!;
        var converter = new Jazor.Compiler.AstConverter(owner, compilation.GetSemanticModel(tree));
        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(
            async () => await converter.Convert());
        StringAssert.Contains(error.Message, "multiple interface bindings with the same erased accessor slot");
        Assert.AreEqual("Derived", tree.GetText().ToString(error.SourceLocation.SourceSpan));
    }
    [TestMethod]
    public Task Convert_DerivedEventContract_ReusesInheritedAccessorSlot()
        => RunScenarioAsync("""
            using System;
            public static class Owner
            {
                public interface ISource { event Action Changed; }
                public class Source : ISource
                {
                    public event Action Changed;
                    public void Raise() => Changed?.Invoke();
                }

                public sealed class Derived : Source { }
                public static void Add(ISource source, Action handler) => source.Changed += handler;
            }
            """, """
            import assert from "node:assert/strict";
            import { Add, Derived } from "./owner.mjs";

            const source = new Derived();
            let calls = 0;
            Add(source, () => calls++);
            source.Raise();
            assert.equal(calls, 1);
            assert.deepEqual(Object.getOwnPropertyNames(Derived.prototype), ["constructor"]);
            """, ("Owner", "owner.mjs"));

    [TestMethod]
    public Task Convert_CustomModuleEvent_InitializesOwnerBeforeSubscription()
        => RunScenarioAsync("""
            using System;
            [ECMAScript.ECMAScriptModule("./owner.mjs")]
            public static class Owner
            {
                private static Action handler;
                private static int trace;
                static Owner() => trace = 10;

                public static event Action Changed
                {
                    add { trace += 2; handler = value; }
                    remove { trace += 3; handler = null; }
                }

                public static int Raise()
                {
                    handler?.Invoke();
                    return trace;
                }
            }

            [ECMAScript.ECMAScriptModule("./consumer.mjs")]
            public static class Consumer
            {
                public static void Add(Action handler) => Owner.Changed += handler;
                public static void Remove(Action handler) => Owner.Changed -= handler;
            }
            """, """
            import assert from "node:assert/strict";
            import { Raise } from "./owner.mjs";
            import { Add, Remove } from "./consumer.mjs";

            let calls = 0;
            const handler = () => calls++;
            Add(handler);
            assert.equal(Raise(), 12);
            Remove(handler);
            assert.equal(Raise(), 15);
            assert.equal(calls, 1);
            """, ("Owner", "owner.mjs"), ("Consumer", "consumer.mjs"));

    [TestMethod]
    public Task Convert_EquivalentClosedEventContracts_ShareOneImplementation()
        => RunScenarioAsync("""
            using System;
            public static class Owner
            {
                public interface ISource<T> { event Action Changed; }
                public sealed class Source : ISource<int>, ISource<string>
                {
                    public event Action Changed;
                    public void Raise() => Changed?.Invoke();
                }

                public static Source Create() => new();
                public static void Add(ISource<int> source, Action handler) => source.Changed += handler;
                public static void Remove(ISource<string> source, Action handler) => source.Changed -= handler;
            }
            """, """
            import assert from "node:assert/strict";
            import { Create, Add, Remove } from "./owner.mjs";
            globalThis.__jazorTest("equivalent interface event slots share their invocation list", () => {
                const source = Create();
                let calls = 0;
                const handler = () => calls++;
                Add(source, handler);
                source.Raise();
                Remove(source, handler);
                source.Raise();
                assert.equal(calls, 1);
            });
            """, ("Owner", "owner.mjs"));
}
