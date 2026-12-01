namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task ExtensionBlocks_StaticDisambiguationSelectsTheExactAccessorAndOverload()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public sealed class Counter
                {
                    public int Count;
                }

                extension(Counter counter)
                {
                    public int Value
                    {
                        get => counter.Count;
                        set => counter.Count = value;
                    }

                    public int Add(int amount) => counter.Count + amount;
                    public int Add(string text) => counter.Count + text.Length;
                }

                public static int Run()
                {
                    Counter counter = new();
                    M.set_Value(counter, 9);
                    int read = M.get_Value(counter);
                    return read * 100 + M.Add(counter, 3) * 10 + M.Add(counter, "xy");
                }
            }
            """, null, Expected: "1031"));

    [TestMethod]
    public Task ExtensionBlocks_BindStaticAndInstanceMembersToTheirAuthoredBodies()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System;

            public sealed class Counter
            {
                public int Value;
            }

            public static class CounterExtensions
            {
                extension(Counter counter)
                {
                    public int ReadOnly => counter.Value;

                    public int WriteOnly
                    {
                        set { counter.Value = value; }
                    }

                    public int Add(int value) => counter.Value + value;
                    public static int Seed => 7;
                    public static int Double(int value) => value * 2;
                }

                extension(string text)
                {
                    public int Size => text.Length;
                }
            }

            public static class M
            {
                public static bool Run()
                {
                    Counter counter = new();
                    counter.WriteOnly = Counter.Seed;
                    Func<int, int> twice = Counter.Double;
                    Func<Counter, int, int> unbound = CounterExtensions.Add;
                    Func<int, int> bound = counter.Add;
                    return counter.ReadOnly == 7 && twice(5) == 10 &&
                        unbound(counter, 2) == 9 && bound(3) == 10 && "abc".Size == 3;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task ArgumentAdaptation_OptionalHostParameterConvertsNullToUndefinedWithoutDroppingSlot()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;

            [ECMAScript]
            public sealed class Host
            {
                public extern int Read([ECMAScriptOptional] int? value, int marker);
            }

            public static class M
            {
                public static bool Run(Host host)
                    => host.Read(null, 7) == 27 && host.Read(0, 8) == 8;
            }
            """, null, Arguments: "[{ Read(value, marker) { return arguments.length !== 2 ? -1 : value === undefined ? 20 + marker : value + marker; } }]",
            Expected: "true"));

    [TestMethod]
    public Task ConstructorInArguments_DistinguishParenthesizedStorageFromConvertedValue()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                private static int slot;

                public sealed class Reader
                {
                    public int Value;
                    public Reader(in int value, int ignored) { Value = value; }
                    public Reader(in long value, int ignored) { Value = (int)value; }
                }

                private static int Change() => slot = 8;

                public static bool Run()
                {
                    slot = 3;
                    Reader live = new((slot), Change());
                    slot = 3;
                    Reader converted = new((long)slot, Change());
                    return live.Value == 8 && converted.Value == 3;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task RuntimeFieldAndMethodNames_PreserveTupleAliasesAndIndependentInheritedSlots()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using ECMAScript;

            public static class M
            {
                public class Base
                {
                    private int Read(int value) => value + 50;
                    [ECMAScriptName("renamed")]
                    public int Read(string value) => value.Length;
                    public int ReadBase() => Read(1);
                }

                public sealed class Derived : Base
                {
                    public int Read(bool value) => value ? 2 : 3;
                }

                public static bool Run()
                {
                    (int left, int right) value = (3, 4);
                    var item = new Derived();
                    return value.left == value.Item1 && value.right == value.Item2 &&
                        item.Read(true) == 2 && item.Read("abc") == 3 && item.ReadBase() == 51;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task ExtensionBlocks_BindModuleLocalHelpersWithoutAddingAStaticOwner()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System;

            public static class M
            {
                extension(string value)
                {
                    public int AddLength(int extra) => value.Length + extra;
                }

                public static int Run()
                {
                    string value = "started";
                    Func<int, int> bound = value.AddLength;
                    value = "changed again";
                    return bound(2) + M.AddLength(value, 3);
                }
            }
            """, null, Expected: "25"));

    [TestMethod]
    public Task NestedCollectionInitializer_PreservesAnExistingCollectionAndAppendsInOrder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System.Collections;

            public static class M
            {
                public sealed class Digits : IEnumerable
                {
                    public int Value { get; private set; }
                    public void Add(int digit) => Value = Value * 10 + digit;
                    public IEnumerator GetEnumerator() => throw null!;
                }

                public sealed class Container
                {
                    public Digits Values { get; } = new() { 4 };
                }

                public static int Run()
                {
                    var container = new Container { Values = { 7, 9 } };
                    return container.Values.Value;
                }
            }
            """, null, Expected: "479"));

    [TestMethod]
    public Task StructuralCollectionInitializer_LowersTypedSelectorToOwnPropertyKey()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            using System;
            using System.Collections;
            using ECMAScript;

            public sealed record Fields([property: ECMAScriptName("__proto__")] string Prototype);
            [ECMAScript]
            public sealed record Values : IEnumerable
            {
                public extern void Add([ECMAScriptPropertyPath(true)] Func<Fields, string> field, string? value);
                public extern IEnumerator GetEnumerator();
            }

            public static class M
            {
                public static bool Run(Func<Values, bool> check)
                    => check(new Values { { fields => fields.Prototype, null } });
            }
            """, null,
            Arguments: "[value => Object.hasOwn(value, '__proto__') && value.__proto__ === null && Object.getPrototypeOf(value) === Object.prototype]",
            Expected: "true"));
    [TestMethod]
    public Task NestedArrayInitializer_EvaluatesComputedIndexOnceAndMutatesTheExistingElement()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(113, """
            public static class M
            {
                public sealed class Entry
                {
                    public int Value { get; set; }
                    public int Original { get; } = 13;
                }

                public sealed class Container
                {
                    public Entry[] Entries { get; } = [new Entry(), new Entry()];
                }

                public static bool Run()
                {
                    int calls = 0;
                    int Select() => ++calls;
                    var container = new Container { Entries = { [Select()] = { Value = 7 } } };
                    return calls == 1 && container.Entries[0].Value == 0 &&
                        container.Entries[1].Value == 7 && container.Entries[1].Original == 13;
                }
            }
            """, null, Expected: "true"));
}
