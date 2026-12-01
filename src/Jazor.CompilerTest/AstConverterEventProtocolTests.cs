using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed partial class AstConverterEventProtocolTests
{
    [TestMethod]
    public async Task Convert_ModuleEvent_InitializesOwnerBeforeExternalSubscription()
    {
        await RunScenarioAsync("""
            using System;

            [ECMAScript.ECMAScriptModule("./owner.mjs")]
            public static class Owner
            {
                private static int trace;
                public static event Action? Changed;
                static Owner() => Changed += () => trace = trace * 10 + 1;
                public static void Mark() => trace = trace * 10 + 2;
                public static int Raise()
                {
                    Changed?.Invoke();
                    return trace;
                }
            }

            [ECMAScript.ECMAScriptModule("./consumer.mjs")]
            public static class Consumer
            {
                public static void Subscribe() => Owner.Changed += Owner.Mark;
            }
            """, """
            import assert from "node:assert/strict";
            import { Raise } from "./owner.mjs";
            import { Subscribe } from "./consumer.mjs";

            Subscribe();
            assert.equal(Raise(), 12);
            """, ("Owner", "owner.mjs"), ("Consumer", "consumer.mjs"));
    }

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

    [TestMethod]
    public async Task Convert_EventMethodGroup_CapturesHandlerBeforeEventAccessorDispatch()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public sealed class Runtime
                {
                    public event Action? Changed;
                    public void Record() { }
                }

                public static void Add(Func<Runtime> target, Func<Runtime> receiver)
                    => target().Changed += receiver().Record;
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Add, Runtime } from "./owner.mjs";
            globalThis.__jazorTest("event receiver and callback are evaluated before dispatch", () => {
                const trace = [];
                const source = new Runtime();
                assert.throws(() => Add(() => { trace.push("event"); return null; },
                    () => { trace.push("handler"); return source; }), TypeError);
                assert.deepEqual(trace, ["event", "handler"]);

                const first = new Error("handler lookup");
                const second = new Error("accessor lookup");
                const event = new Proxy(source, { get() { throw second; } });
                const handler = new Proxy(source, { get() { throw first; } });
                assert.throws(() => Add(() => event, () => handler), error => error === first);
            });
            """, ("Owner", "owner.mjs"));
    }

    [TestMethod]
    public async Task Convert_ImportedSourceMethodGroup_MatchesSavedDelegateInAnotherModule()
    {
        const string source = """
            using System;
            [ECMAScript.ECMAScriptModule("./owner.mjs")]
            public static class Owner
            {
                public static event Action? Changed;
                public static void Record() { }
                public static Action Saved() => Record;
                public static bool HasHandler() => Changed != null;
                public sealed class Listener
                {
                    public void Record() { }
                }
            }

            [ECMAScript.ECMAScriptModule("./consumer.mjs")]
            public static class Consumer
            {
                public static void Add() => Owner.Changed += Owner.Record;
                public static void Remove() => Owner.Changed -= Owner.Saved();
                public static void AddInstance(Owner.Listener listener) => Owner.Changed += listener.Record;
                public static void RemoveInstance(Owner.Listener listener)
                {
                    Action saved = listener.Record;
                    Owner.Changed -= saved;
                }
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { HasHandler, Listener } from "./owner.mjs";
            import { Add, Remove, AddInstance, RemoveInstance } from "./consumer.mjs";
            globalThis.__jazorTest("imported static group matches its saved callable", () => {
                Add();
                assert.equal(HasHandler(), true);
                Remove();
                assert.equal(HasHandler(), false);

                const listener = new Listener();
                AddInstance(listener);
                assert.equal(HasHandler(), true);
                RemoveInstance(new Listener());
                assert.equal(HasHandler(), true);
                RemoveInstance(listener);
                assert.equal(HasHandler(), false);
            });
            """, ("Owner", "owner.mjs"), ("Consumer", "consumer.mjs"));
    }

    [TestMethod]
    public async Task Convert_CustomEvent_ForwardsDelegateIdentityAndAccessorEffects()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public interface IEvent { event Action Changed; }
                public sealed class Runtime : IEvent
                {
                    private event Action? Backing;
                    private int _trace;
                    public int Trace() => _trace;
                    private void Record() { _trace = _trace * 10 + 3; }
                    event Action IEvent.Changed
                    {
                        add { _trace = _trace * 10 + 1; Backing += value; }
                        remove { _trace = _trace * 10 + 2; Backing -= value; }
                    }
                    public void Subscribe() { ((IEvent)this).Changed += Record; }
                    public void Unsubscribe() { ((IEvent)this).Changed -= Record; }
                    public void Raise() => Backing?.Invoke();
                }
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Runtime } from "./owner.mjs";
            globalThis.__jazorTest("explicit custom event forwards duplicate handlers", () => {
                const source = new Runtime();
                source.Subscribe();
                source.Subscribe();
                source.Unsubscribe();
                source.Raise();
                assert.equal(source.Trace(), 1123);
                source.Unsubscribe();
                source.Raise();
                assert.equal(source.Trace(), 11232);
            });
            """, ("Owner", "owner.mjs"));
    }

    [TestMethod]
    public async Task Convert_InheritedEventInterfaceDispatch_UsesReimplementationOnlyWhenDeclared()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public interface IEvent { event Action? Changed; }
                public class Base : IEvent
                {
                    public event Action? Changed;
                    public void RaiseBase() => Changed?.Invoke();
                }

                public sealed class Inherited : Base
                {
                    public new event Action? Changed;
                    public void RaiseLocal() => Changed?.Invoke();
                }

                public sealed class Reimplemented : Base, IEvent
                {
                    public new event Action? Changed;
                    public void RaiseLocal() => Changed?.Invoke();
                }

                public static void Add(IEvent source, Action handler) => source.Changed += handler;
                public static void Remove(IEvent source, Action handler) => source.Changed -= handler;
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Inherited, Reimplemented, Add, Remove } from "./owner.mjs";
            globalThis.__jazorTest("interface dispatch follows inherited and redeclared bindings", () => {
                const inherited = new Inherited();
                const reimplemented = new Reimplemented();
                const trace = [];
                const inheritedHandler = () => trace.push("base");
                const reimplementedHandler = () => trace.push("local");
                Add(inherited, inheritedHandler);
                Add(reimplemented, reimplementedHandler);
                inherited.RaiseLocal();
                reimplemented.RaiseBase();
                assert.deepEqual(trace, []);
                inherited.RaiseBase();
                reimplemented.RaiseLocal();
                assert.deepEqual(trace, ["base", "local"]);
                Remove(inherited, inheritedHandler);
                Remove(reimplemented, reimplementedHandler);
                inherited.RaiseBase();
                reimplemented.RaiseLocal();
                assert.deepEqual(trace, ["base", "local"]);
            });
            """, ("Owner", "owner.mjs"));
    }

    [TestMethod]
    public async Task Convert_VirtualAndAbstractEvents_DispatchAccessorsWithoutSharingDeclaredStorage()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public interface IEvent { event Action? Required; }
                public abstract class Base : IEvent
                {
                    public virtual event Action? Changed;
                    public abstract event Action? Required;
                    public void RaiseBase() => Changed?.Invoke();
                }

                public class Derived : Base
                {
                    public override event Action? Changed;
                    public override event Action? Required;
                    public int BaseCalls { get; private set; }
                    private void Record() => BaseCalls++;
                    public void Setup() => base.Changed += Record;
                    public void RemoveBase() => base.Changed -= Record;
                    public bool BaseListIndependent() => Changed == null;
                    public void RaiseDerived() => Changed?.Invoke();
                    public void RaiseRequired() => Required?.Invoke();
                }

                public sealed class Hidden : Derived
                {
                    public new event Action? Changed;
                    private event Action? Backing;
                    public override event Action? Required
                    {
                        add => Backing += value;
                        remove => Backing -= value;
                    }
                    public void RaiseHidden() => Changed?.Invoke();
                    public void RaiseForwarded() => Backing?.Invoke();
                }

                public static void Add(Base source, Action handler) => source.Changed += handler;
                public static void Remove(Base source, Action handler) => source.Changed -= handler;
                public static void AddHidden(Hidden source, Action handler) => source.Changed += handler;
                public static void AddRequired(Base source, Action handler) => source.Required += handler;
                public static void RemoveRequired(IEvent source, Action handler) => source.Required -= handler;
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Derived, Hidden, Add, Remove, AddHidden, AddRequired, RemoveRequired } from "./owner.mjs";
            globalThis.__jazorTest("virtual and abstract slots dispatch to concrete accessors", () => {
                const source = new Hidden();
                const trace = [];
                const derived = () => trace.push("derived");
                const hidden = () => trace.push("hidden");
                const required = () => trace.push("required");
                source.Setup();
                assert.equal(source.BaseListIndependent(), true);
                source.RaiseBase();
                assert.equal(source.BaseCalls, 1);
                source.RemoveBase();
                source.RaiseBase();
                assert.equal(source.BaseCalls, 1);
                assert.equal(source.BaseListIndependent(), true);
                Add(source, derived);
                Add(source, derived);
                Remove(source, derived);
                AddHidden(source, hidden);
                AddRequired(source, required);
                AddRequired(source, required);
                RemoveRequired(source, required);
                source.RaiseBase();
                source.RaiseDerived();
                source.RaiseHidden();
                source.RaiseRequired();
                source.RaiseForwarded();
                assert.deepEqual(trace, ["derived", "hidden", "required"]);
                const fieldLike = new Derived();
                AddRequired(fieldLike, required);
                fieldLike.RaiseRequired();
                RemoveRequired(fieldLike, required);
                fieldLike.RaiseRequired();
                assert.deepEqual(trace, ["derived", "hidden", "required", "required"]);
            });
            """, ("Owner", "owner.mjs"));
    }

    [TestMethod]
    public async Task Convert_ComposedDelegates_RemoveLastMatchingSubsequenceAndRetainSnapshot()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public sealed class Runtime
                {
                    private event Action? Changed;
                    private Action? _forward;
                    public int Trace { get; private set; }
                    public void Add(Action? first, Action? second) => Changed += first + second;
                    public void Remove(Action? first, Action? second) => Changed -= first + second;
                    public void AddDifference(Action? first, Action? second) => Changed += first - second;
                    public Action? Snapshot() => Changed;
                    public void Raise() => Changed?.Invoke();
                    public void AddMethodGroups() => Changed += (Action)One + Two;
                    public void RemoveMethodGroups() => Changed -= (Action)One + Two;
                    public void ComposeField() { _forward += One; _forward += Two; Changed += _forward; }
                    private void One() => Trace = Trace * 10 + 1;
                    private void Two() => Trace = Trace * 10 + 2;
                }
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Runtime } from "./owner.mjs";

            globalThis.__jazorTest("composed event handlers preserve CLR invocation lists", () => {
                const source = new Runtime();
                const trace = [];
                const a = () => trace.push("a");
                const b = () => trace.push("b");
                const c = () => trace.push("c");
                source.Add(a, b);
                source.Add(a, c);
                source.Add(a, b);
                source.Remove(a, b);
                source.Raise();
                assert.deepEqual(trace, ["a", "b", "a", "c"]);

                const saved = source.Snapshot();
                const mutation = () => { trace.push("mutation"); source.Remove(a, b); };
                source.Remove(saved, null);
                assert.equal(source.Snapshot(), null);
                source.Add(mutation, saved);
                trace.length = 0;
                source.Raise();
                assert.deepEqual(trace, ["mutation", "a", "b", "a", "c"]);
                trace.length = 0;
                source.Raise();
                assert.deepEqual(trace, ["mutation", "a", "c"]);

                const remaining = source.Snapshot();
                source.Remove(remaining, null);
                source.AddDifference(saved, b);
                source.AddDifference(a, null);
                source.AddDifference(null, a);
                source.AddDifference(a, a);
                trace.length = 0;
                source.Raise();
                assert.deepEqual(trace, ["a", "a", "c", "a"]);

                const bound = new Runtime();
                bound.AddMethodGroups();
                bound.Raise();
                assert.equal(bound.Trace, 12);
                bound.RemoveMethodGroups();
                assert.equal(bound.Snapshot(), null);
                bound.ComposeField();
                bound.Raise();
                assert.equal(bound.Trace, 1212);
                bound.RemoveMethodGroups();
                assert.equal(bound.Snapshot(), null);
            });
            """, ("Owner", "owner.mjs"));
    }

    [TestMethod]
    public async Task Convert_DelegateEquality_UsesOrderedCallbackReceiverPairsAndEvaluatesOperandsOnce()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public sealed class Runtime
                {
                    public event Action? Changed;
                    private void Record() { }
                    private static void StaticRecord() { }
                    public void Subscribe() => Changed += Record;
                    public bool SameSnapshot() => Changed == Changed;
                    public bool SameStatic() => (Action)StaticRecord == (Action)StaticRecord;
                    public bool SameGroup(Runtime other)
                    {
                        Action left = Record;
                        Action right = other.Record;
                        return left == right;
                    }
                    public bool SnapshotMatchesGroup() => Changed == (Action)Record;
                    public bool DifferentLambdas()
                    {
                        Action first = () => { };
                        Action second = () => { };
                        return first != second && first == first;
                    }
                    public bool SameOrderedList(Action one, Action two)
                        => one + two == one + two && one + two != two + one && one + one != one;
                    public bool Read(Func<Runtime> left, Func<Runtime> right)
                        => left().Changed == right().Changed;
                }
            }
            """;
        await RunScenarioAsync(source, """
            import assert from "node:assert/strict";
            import { Runtime } from "./owner.mjs";
            globalThis.__jazorTest("delegate equality compares ordered callback and receiver pairs", () => {
                const first = new Runtime(), second = new Runtime();
                assert.equal(first.SameSnapshot(), true);
                assert.equal(first.SameStatic(), true);
                assert.equal(first.SameGroup(first), true);
                assert.equal(first.SameGroup(second), false);
                assert.equal(first.DifferentLambdas(), true);
                assert.equal(first.SameOrderedList(() => {}, () => {}), true);
                assert.equal(first.SnapshotMatchesGroup(), false);
                first.Subscribe();
                second.Subscribe();
                assert.equal(first.SnapshotMatchesGroup(), true);
                assert.equal(first.SameSnapshot(), true);
                const order = [];
                assert.equal(first.Read(() => { order.push("left"); return first; },
                    () => { order.push("right"); return second; }), false);
                assert.deepEqual(order, ["left", "right"]);
            });
            """, ("Owner", "owner.mjs"));
    }

    [TestMethod]
    public async Task Convert_DelegateEquality_AnchorsComparisonToItsAuthoredSpan()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public static bool Same(Action left, Action right) => left != right;
            }
            """;
        var compilation = CompileSource(source, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner");
        Assert.IsNotNull(owner);
        var module = await new AstConverter(owner, compilation.GetSemanticModel(tree)).Convert();
        Assert.IsNotNull(module);
        var comparison = tree.GetRoot().DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BinaryExpressionSyntax>().Single();
        var span = comparison.GetLocation().GetMappedLineSpan();
        Assert.Contains(new SourceOrigin(span.Path, span.StartLinePosition.Line, span.StartLinePosition.Character,
            span.EndLinePosition.Line, span.EndLinePosition.Character), Origins(module));

        static IEnumerable<SourceOrigin> Origins(Acornima.Ast.Node node)
        {
            if (node.UserData is SourceOrigin origin)
                yield return origin;
            foreach (var child in node.ChildNodes)
                foreach (var childOrigin in Origins(child))
                    yield return childOrigin;
        }
    }

    [TestMethod]
    public async Task Convert_FieldLikeEventAssignment_ReportsAuthoredWrite()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public static event Action? Changed;
                public static void Clear() => Changed = null;
            }
            """;
        var compilation = CompileSource(source, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner");
        Assert.IsNotNull(owner);
        var converter = new AstConverter(owner, compilation.GetSemanticModel(tree));
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, "Direct assignment to event storage");
        Assert.AreEqual("Changed = null", tree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_GenericStaticEvent_ReportsSourceInsteadOfSharingClosedTypeStorage()
    {
        const string source = """
            using System;
            public static class Owner
            {
                public sealed class Runtime<T>
                {
                    public static event Action? Changed;
                }
            }
            """;
        var compilation = CompileSource(source, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner");
        Assert.IsNotNull(owner);
        var converter = new AstConverter(owner, compilation.GetSemanticModel(tree));
        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, "separate runtime state for each closed type");
        Assert.AreEqual("Changed", tree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public Task Convert_HostEventHandlers_PreserveStaticAndInstanceOwnersOnRemoval()
        => RunScenarioAsync("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public class Recorder
            {
                [ECMAScriptName("write")]
                public extern void Record(int value);
                [ECMAScriptName("writeStatic")]
                public static extern void RecordStatic(int value);
            }

            public static class Owner
            {
                private static event Action<int> Changed;
                public static void Add(Recorder recorder)
                {
                    Changed += recorder.Record;
                    Changed += Recorder.RecordStatic;
                }
                public static void Remove(Recorder recorder)
                {
                    Changed -= recorder.Record;
                    Changed -= Recorder.RecordStatic;
                }
                public static void Raise(int value) => Changed?.Invoke(value);
            }
            """, """
            import assert from "node:assert/strict";
            import { Add, Remove, Raise } from "./owner.mjs";
            globalThis.__jazorTest("native host method owners participate in handler identity", () => {
                const trace = [];
                globalThis.Recorder = {
                    writeStatic(value) { assert.equal(this, Recorder); trace.push(value * 10); }
                };
                const recorder = {
                    write(value) { assert.equal(this, recorder); trace.push(value); }
                };
                Add(recorder);
                Raise(2);
                Remove(recorder);
                Raise(3);
                assert.deepEqual(trace, [2, 20]);
            });
            """, ("Owner", "owner.mjs"));

    [TestMethod]
    [DataRow("[ECMAScriptInline(\"Math.abs(__arg1)\")]", "int value", "Func<int, int>")]
    [DataRow("[ECMAScriptFixedBooleanArgument(0, true)]", "int value", "Func<int, int>")]
    [DataRow("", "[ECMAScriptOptional] int? value", "Func<int?, int>")]
    [DataRow("[ECMAScriptOptional]", "int value", "Func<int, int>")]
    [DataRow("", "[ECMAScriptPropertyPath] Func<string, int> selector", "Func<Func<string, int>, int>")]
    [DataRow("", "params int[] values", "Func<int[], int>")]
    public async Task Convert_HostEventMethodGroupRequiringAdapter_ReportsCallbackLocation(
        string attribute, string parameter, string delegateType)
    {
        var compilation = CompileSource($$"""
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class Recorder
            {
                {{attribute}}
                public static extern int Record({{parameter}});
            }

            public static class Owner
            {
                private static event {{delegateType}} Changed;
                public static void Add() => Changed += Recorder.Record;
            }
            """, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner")!;
        var converter = new AstConverter(owner, compilation.GetSemanticModel(tree));

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, "Host method 'Record' requires a call adapter.");
        Assert.AreEqual("Recorder.Record", tree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("host.Measure", "Host host", "Func<int, int>", "requires a call adapter.")]
    [DataRow("record.GetValue<int>", "Vue.PartialRecord<Props> record", "Func<Func<Props, int>, int?>", "is outside the compiler-owned event protocol.")]
    public async Task Convert_ProjectedEventMethodGroupWithoutStableCallback_ReportsCallbackLocation(
        string callback, string parameter, string delegateType, string diagnostic)
    {
        var compilation = CompileSource($$"""
            using System;
            using ECMAScript;

            [ECMAScript]
            public sealed class Host;

            [ECMAScript]
            public static class Extensions
            {
                public static extern int Measure(this Host host, int value);
            }

            public sealed record Props(int Value) : Vue.VueProps;

            public static class Owner
            {
                private static event {{delegateType}} Changed;
                public static void Add({{parameter}}) => Changed += {{callback}};
            }
            """, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner")!;
        var converter = new AstConverter(owner, compilation.GetSemanticModel(tree));

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, diagnostic);
        Assert.AreEqual(callback, tree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public Task Convert_VariantEventDelegate_PreservesCallbackIdentity()
        => RunScenarioAsync("""
            using System;

            public static class Owner
            {
                private static event Action<string> Changed;
                public static void Add(Action<object> handler) => Changed += handler;
                public static void Remove(Action<object> handler) => Changed -= (Action<string>)handler;
                public static void Raise(string value) => Changed?.Invoke(value);
            }
            """, """
            import assert from "node:assert/strict";
            import { Add, Remove, Raise } from "./owner.mjs";
            globalThis.__jazorTest("delegate variance preserves event callback identity", () => {
                const trace = [];
                const handler = value => trace.push(value);
                Add(handler);
                Raise("first");
                Remove(handler);
                Raise("second");
                assert.deepEqual(trace, ["first"]);
            });
            """, ("Owner", "owner.mjs"));

    [TestMethod]
    public async Task Convert_ExternalStaticEventWithoutCatalog_ReportsTheSubscription()
    {
        var compilation = CompileSource("""
            using System;
            using ECMAScript;

            [ECMAScript("./external.mjs")]
            public static class External
            {
                public static event Action Changed;
            }

            public static class Owner
            {
                public static void Add(Action callback) => External.Changed += callback;
            }
            """, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner")!;
        var converter = new AstConverter(owner, compilation.GetSemanticModel(tree));

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        StringAssert.Contains(error.Message, "is not declared by a runtime class emitted in the current module.");
        Assert.AreEqual("External.Changed += callback", tree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ImportedEventHandler_UsesTheSameExportForSubscriptionAndRemoval()
    {
        var compilation = CompileSource("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class Recorder
            {
                [ECMAScript("./recorder.mjs")]
                [ECMAScriptName("record")]
                public static extern void Record(int value);
            }

            public static class Owner
            {
                private static event Action<int> Changed;
                public static void Add() => Changed += Recorder.Record;
                public static void Remove() => Changed -= Recorder.Record;
            }
            """, out var tree);
        var owner = compilation.GetTypeByMetadataName("Owner")!;
        var converter = new AstConverter(owner, compilation.GetSemanticModel(tree));

        var module = (await converter.Convert())!;
        var script = module.ToKnRECMAScript();
        var import = module.Body.OfType<Acornima.Ast.ImportDeclaration>().Single();
        Assert.AreEqual("./recorder.mjs", import.Source.Value);
        var specifier = (Acornima.Ast.ImportSpecifier)import.Specifiers.Single();
        Assert.AreEqual("record", ((Acornima.Ast.Identifier)specifier.Imported).Name);
        var callback = System.Text.RegularExpressions.Regex.Escape(specifier.Local.Name);
        Assert.HasCount(2, System.Text.RegularExpressions.Regex.Matches(script, $@"\({callback}, void 0\)"));
    }

    private static async Task RunScenarioAsync(string source, string script, params (string Type, string OutputPath)[] modules)
    {
        var compilation = CompileSource(source, out var tree);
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

    private static CSharpCompilation CompileSource(string source, out SyntaxTree tree)
    {
        tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "EventProtocol.cs");
        var compilation = CSharpCompilation.Create("EventProtocolTests", [tree],
            [.. TestMetadataReferences.Net11,
                MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptModuleAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(ECMAScript.Vue).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static diagnostic => diagnostic.ToString())));

        return compilation;
    }
}
