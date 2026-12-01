namespace Jazor.ComplierTest;

public sealed partial class AstConverterEventProtocolTests
{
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
}
