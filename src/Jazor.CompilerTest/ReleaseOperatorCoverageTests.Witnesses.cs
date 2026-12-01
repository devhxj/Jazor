namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task GenericWitnesses_RejectBoxingThroughEarlierDelegateDeclaration()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System;
            public static class M
            {
                private readonly struct Value;

                private static Func<object> Make<T>(T value)
                {
                    Func<object> result = () => value;
                    int marker = 0;
                    return result;
                }

                public static object Run() => Make(new Value())();
            }
            """, "boxing"));

    [TestMethod]
    public Task GenericWitnesses_RejectBoxingThroughADelegateAssignmentJoin()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System;
            public static class M
            {
                private readonly struct Value
                {
                    public readonly int Number;
                    public Value(int number) => Number = number;
                }
                private static Func<object> Make<T>(T value, bool box)
                {
                    Func<object> result;
                    if (box) result = () => value;
                    else result = () => new object();
                    return result;
                }
                private static Func<object> Forward<T>(T value, bool box) => Make(value, box);
                public static object Run(bool box) => Forward(new Value(5), box)();
            }
            """, "boxing"));

    [TestMethod]
    public Task GenericWitnesses_ForwardThroughRecursiveHelpersFromConstructor()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System.Numerics;

            public static class M
            {
                private static T First<T>(int depth, T value) where T : IAdditionOperators<T, T, T>
                    => depth == 0 ? checked(default(T) + value) : Second(depth - 1, value);

                private static T Second<T>(int depth, T value) where T : IAdditionOperators<T, T, T>
                    => First(depth, value);

                public sealed class Probe
                {
                    public float Value { get; }
                    public Probe(float value) => Value = Second(2, value);
                }

                public static bool Run() => new Probe(2.25f).Value == 2.25f;
            }
            """, null, Expected: "true"));

    [TestMethod]
    [DataRow("ref T value", "ref value", DisplayName = "Ref forwarding")]
    [DataRow("params T[] values", "value", DisplayName = "Params forwarding")]
    public Task GenericWitnesses_RejectForwardingThroughIneligibleCaller(string parameters, string argument)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, $$"""
            public static class M
            {
                private static T Zero<T>() => default;
                private static T Forward<T>({{parameters}}) => Zero<T>();

                public static int Run()
                {
                    int value = 42;
                    return Forward({{argument}});
                }
            }
            """, "require a closed type argument"));

    [TestMethod]
    public Task GenericWitnesses_CheckedAdditionUsesSourceInterfaceFallback()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System.Numerics;

            public static class M
            {
                public sealed class Number(int value) : IAdditionOperators<Number, Number, Number>
                {
                    public int Value => value;
                    public static Number operator +(Number left, Number right) => new(left.Value + right.Value);
                }

                private static T Add<T>(T left, T right) where T : IAdditionOperators<T, T, T>
                    => checked(left + right);

                public static int Run() => Add(new Number(2), new Number(3)).Value;
            }
            """, null, Expected: "5"));

    [TestMethod]
    public Task GenericWitnesses_RejectOpenWitnessCallInGenericTypeConstructor()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            public static class M
            {
                private static T Zero<T>() => default;

                public sealed class Probe<T>
                {
                    public T Value { get; }
                    public Probe() => Value = Zero<T>();
                }

                public static int Run() => new Probe<int>().Value;
            }
            """, "require a closed type argument"));

    [TestMethod]
    public Task GenericWitnesses_EraseClassConstrainedDefaultInAnOpenCaller()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            public static class M
            {
                private static T Zero<T>() where T : class => default(T);
                public static T Forward<T>() where T : class => Zero<T>();
                public static bool Run() => Forward<string>() == null;
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task GenericWitnesses_CheckedAdditionPrefersTheAuthoredCheckedOperator()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System.Numerics;
            public static class M
            {
                public sealed class Number(int value) : IAdditionOperators<Number, Number, Number>
                {
                    public int Value => value;
                    public static Number operator +(Number left, Number right)
                        => new(left.Value + right.Value);
                    public static Number operator checked +(Number left, Number right)
                        => new(left.Value + right.Value + 100);
                }
                private static T Checked<T>(T left, T right) where T : IAdditionOperators<T, T, T>
                    => checked(left + right);
                private static T Unchecked<T>(T left, T right) where T : IAdditionOperators<T, T, T>
                    => unchecked(left + right);
                public static int Run()
                    => Checked(new Number(2), new Number(3)).Value + Unchecked(new Number(2), new Number(3)).Value;
            }
            """, null, Expected: "110"));

}
