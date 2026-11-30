using Acornima;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Runtime.Loader;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    public Task SourceBinaryOperators_CallBoundMethodsInOperandOrder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(60, """
            public static class M
            {
                public sealed class C
                {
                    public int Value;
                    public static C operator +(C a, C b) { trace += "+"; return new C { Value = a.Value + b.Value }; }
                    public static bool operator <(C a, C b) { trace += "<"; return a.Value < b.Value; }
                    public static bool operator >(C a, C b) { trace += ">"; return a.Value > b.Value; }
                    public static bool operator ==(C a, C b) { trace += "="; return a.Value == b.Value; }
                    public static bool operator !=(C a, C b) { trace += "!"; return a.Value != b.Value; }
                }

                private static string trace = "";
                private static C Read(int n) { trace += n.ToString(); return new C { Value = n }; }

                public static string Run()
                {
                    C total = Read(1) + Read(2);
                    if (Read(4) < Read(5) && total == Read(3) && Read(6) > Read(5) && total != Read(4))
                        return trace;
                    return "";
                }
            }
            """, null, Expected: "\"12+45<3=65>4!\""));

    [TestMethod]
    public Task SourceUnaryOperators_CallEachBodyOnce()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(61, """
            public static class M
            {
                public sealed class C
                {
                    public static int operator +(C a) { trace += "+"; return 1; }
                    public static int operator -(C a) { trace += "-"; return 2; }
                    public static int operator !(C a) { trace += "!"; return 3; }
                    public static int operator ~(C a) { trace += "~"; return 4; }
                }

                private static string trace = "";
                private static C Read() { trace += "r"; return new C(); }

                public static string Run()
                {
                    int sum = +Read() + -Read() + !Read() + ~Read();
                    return trace + sum.ToString();
                }
            }
            """, null, Expected: "\"r+r-r!r~10\""));

    [TestMethod]
    public Task SourceConversions_BindReturnTypeOverloadsAndPreserveNullAndExceptions()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(62, """
            #nullable enable
            public static class M
            {
                public sealed class C
                {
                    public int Value;
                    public static implicit operator C(int value) { trace += "i"; return new C { Value = value }; }
                    public static explicit operator int(C? value) { trace += "x"; return value?.Value ?? 2; }
                    public static explicit operator string?(C? value)
                    {
                        trace += "s";
                        if (value is null) return null;
                        throw new System.Exception("conversion failed");
                    }
                }

                private static string trace = "";
                private static int Read() { trace += "r"; return 7; }

                public static string Run()
                {
                    C data = Read();
                    C? missing = null;
                    if ((int)data != 7 || (string?)missing is not null || (int)missing != 2) return "";
                    try { _ = (string?)data; }
                    catch (System.Exception error) { return trace + error.Message; }
                    return "";
                }
            }
            """, null, Expected: "\"rixsxsconversion failed\""));

    [TestMethod]
    public Task SourceUpdateOperators_KeepOriginalValueAndSnapshotReceiverAndIndex()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(63, """
            public static class M
            {
                public sealed class N
                {
                    public int Value;
                    public static N operator ++(N value) { trace += "+"; return Make(value.Value + 1); }
                    public static N operator --(N value) { trace += "-"; return Make(value.Value - 1); }
                }
                public sealed class Holder
                {
                    public N Stored = Make(2);
                    public N Property
                    {
                        get { trace += "g"; receiver = replacement; return Stored; }
                        set { trace += "s"; Stored = value; }
                    }
                    public N this[int i]
                    {
                        get { trace += "G"; index = 1; return Stored; }
                        set { trace += i.ToString(); Stored = value; }
                    }
                }

                private static string trace = "";
                private static Holder receiver;
                private static Holder replacement;
                private static int index;
                private static N Make(int value) => new N { Value = value };
                private static Holder Read(Holder value) { trace += "r"; return value; }

                public static string Run()
                {
                    var local = Make(0);
                    var holder = new Holder();
                    var other = new Holder();
                    receiver = holder;
                    replacement = other;
                    index = 0;
                    if ((++local).Value != 1 || (local--).Value != 1 || local.Value != 0) return "";
                    if ((Read(holder).Stored++).Value != 2 || holder.Stored.Value != 3) return "";
                    if ((receiver.Property--).Value != 3 || holder.Stored.Value != 2 || other.Stored.Value != 2) return "";
                    if ((++Read(holder)[index]).Value != 3 || holder.Stored.Value != 3 || index != 1) return "";
                    return trace;
                }
            }
            """, null, Expected: "\"+-r+g-srG+0\""));

    [TestMethod]
    public Task SourceCompoundAssignment_ConvertsResultsBeforeSingleWriteAndPropagatesExceptions()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(64, """
            public static class M
            {
                public sealed class Result
                {
                    public int Value;
                    public static implicit operator N(Result value) { trace += "c"; return Make(value.Value); }
                }

                public sealed class N
                {
                    public int Value;
                    public static Result operator +(N left, N right)
                    {
                        trace += "+";
                        if (right.Value == 0) throw new System.Exception("bad");
                        return new Result { Value = left.Value + right.Value };
                    }
                }

                public sealed class Holder
                {
                    public N Stored = Make(2);
                    public N Property
                    {
                        get { trace += "g"; return Stored; }
                        set { trace += "s"; Stored = value; }
                    }
                    public N this[int i]
                    {
                        get { trace += "G"; return Stored; }
                        set { trace += i.ToString(); Stored = value; }
                    }
                }

                private static string trace = "";
                private static N Make(int value) => new N { Value = value };
                private static N Right(int value) { trace += "v"; return Make(value); }
                private static Holder Read(Holder value) { trace += "r"; return value; }
                private static int Index() { trace += "i"; return 0; }

                public static string Run()
                {
                    var holder = new Holder();
                    if ((Read(holder).Property += Right(3)).Value != 5) return "";
                    if ((Read(holder)[Index()] += Right(4)).Value != 9) return "";
                    try { Read(holder)[Index()] += Right(0); }
                    catch (System.Exception error)
                    {
                        if (holder.Stored.Value == 9) return trace + error.Message;
                    }
                    return "";
                }
            }
            """, null, Expected: "\"rgv+csriGv+c0riGv+bad\""));

    [TestMethod]
    public Task SourceTruthOperators_GuardConditionsAndShortCircuitOppositeBranches()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(65, """
            public static class M
            {
                public sealed class Gate
                {
                    public int Value;
                    public static bool operator true(Gate gate) { trace += "t"; return gate.Value == 1; }
                    public static bool operator false(Gate gate) { trace += "f"; return gate.Value == 2; }
                    public static Gate operator &(Gate left, Gate right) { trace += "&"; return right; }
                    public static Gate operator |(Gate left, Gate right) { trace += "|"; return right; }
                }

                private static string trace = "";
                private static Gate Read(int value) { trace += value.ToString(); return new Gate { Value = value }; }

                public static string Run()
                {
                    if (Read(0)) return "";
                    var n = Read(1) ? 7 : 0;
                    var shortAnd = Read(2) && Read(8);
                    var longAnd = Read(0) && Read(3);
                    var shortOr = Read(1) || Read(8);
                    var longOr = Read(0) || Read(4);
                    return n == 7 && shortAnd.Value == 2 && longAnd.Value == 3 &&
                        shortOr.Value == 1 && longOr.Value == 4 ? trace : "";
                }
            }
            """, null, Expected: "\"0t1t2f0f3&1t0t4|\""));

    [TestMethod]
    public async Task LiftedMappedOperators_GuardUnaryAndBinaryImportsWithNullableBranches()
    {
        var script = await Compile("""
            using System;
            public static class M
            {
                public static TimeSpan? Negate(TimeSpan? value) => -value;
                public static TimeSpan? Run(TimeSpan? a, TimeSpan? b) => a + b;
                public static bool Equal(TimeSpan? a, TimeSpan? b) => a == b;
                public static bool Less(TimeSpan? a, TimeSpan? b) => a < b;
            }
            """);

        _ = new Parser().ParseModule(script);
        Assert.Contains("./clr/System/TimeSpanModule.js", script);
        Assert.Contains("=== null ?", script);
        Assert.Contains("? null :", script);
        Assert.Contains("? false :", script);
        Assert.Contains("_e8e884a7b14ce4b4", script);
    }

    [TestMethod]
    public Task LiftedBigIntegerOperators_SkipArithmeticAndPreserveMixedOperandSideEffects()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(60, """
            using System.Numerics;
            public static class M
            {
                private static int reads;
                private static BigInteger Read() { reads++; return 2; }
                public static int Run()
                {
                    BigInteger? missing = null;
                    BigInteger? value = Read();
                    if ((missing + Read()) is not null || (value + Read()) is null ||
                        -missing is not null || (missing < Read()))
                        return -1;
                    int? shift = 2;
                    if ((value << shift) != new BigInteger(8) || (missing << shift) is not null)
                        return -2;
                    return reads;
                }
            }
            """, null, Expected: "4"));

    [TestMethod]
    public Task LiftedBigIntegerUpdates_PreservePostfixAndWriteNullThroughSetter()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(63, """
            using System.Numerics;
            public static class M
            {
                private static int reads;
                private static int writes;
                private static BigInteger? stored;
                private static BigInteger? Value
                {
                    get { reads++; return stored; }
                    set { writes++; stored = value; }
                }
                public static int Run()
                {
                    BigInteger? previous = Value++;
                    if (previous is not null || stored is not null) return -1;
                    stored = new BigInteger(3);
                    previous = Value++;
                    if (previous != new BigInteger(3)) return -2;
                    if (stored != new BigInteger(4)) return -3;
                    if (--Value != new BigInteger(3) || stored != new BigInteger(3)) return -4;
                    return reads * 10 + writes;
                }
            }
            """, null, Expected: "33"));

    [TestMethod]
    public Task LiftedBigIntegerCompoundAssignment_EvaluatesRhsAndPreservesNull()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(64, """
            using System.Numerics;
            public static class M
            {
                private static int reads;
                private static BigInteger Read() { reads++; return 2; }
                public static int Run()
                {
                    BigInteger? value = null;
                    value += Read();
                    if (value is not null) return -1;
                    value = Read();
                    value += Read();
                    return value == (BigInteger)4 ? reads : -2;
                }
            }
            """, null, Expected: "3"));

    [TestMethod]
    public Task SourceConversion_ExpressionBodiedReturnCallsImplicitOperator()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(62, """
            public static class M
            {
                public static int? Run() => new Wrapper();

                public sealed class Wrapper
                {
                    public static implicit operator int?(Wrapper wrapper) => 5;
                }
            }
            """, null, Expected: "5"));

    [TestMethod]
    [DataRow("-value")]
    [DataRow("value + value")]
    public Task LiftedSourceValueTypeOperators_ReportUnsupportedCarrierAtExpression(string expression)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(60, $$"""
            public static class M
            {
                public static Number? Run(Number? value) => {{expression}};
            }
            public readonly struct Number
            {
                public static Number operator -(Number value) => value;
                public static Number operator +(Number left, Number right) => left;
            }
            """, "requires an explicit whitelist/ECMAScript mapping"));

    [TestMethod]
    [DataRow("IOperators<T>", "Add<Number>")]
    public Task ConstrainedGenericOperators_ReportUnresolvedImplementationEvenWhenCallerIsClosed(string contract, string call)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, $$"""
            public static class M
            {
                public interface IOperators<T> where T : IOperators<T>
                {
                    static abstract T operator +(T left, T right);
                }

                public sealed class Number : IOperators<Number>
                {
                    public static Number operator +(Number left, Number right) => right;
                }

                private static T Add<T>(T a, T b) where T : {{contract}} => checked(a + b);
                private static T Forward<T>(T a, T b) where T : {{contract}} => Add(a, b);
                public static void Run() { _ = {{call}}(default, default); }
            }
            """, "requires a concrete generic runtime implementation"));

    [TestMethod]
    public async Task ConstrainedGenericAddition_UsesConcreteNumericAndAuthoredWitnesses()
    {
        const string source = """
            using System.Numerics;
            public static class M
            {
                private static int trace;
                private static T Add<T>(T a, T b) where T : IAdditionOperators<T, T, T> => a + b;
                private static T CheckedAdd<T>(T a, T b) where T : IAdditionOperators<T, T, T> => checked(a + b);
                private static T Forward<T>(T a, T b) where T : IAdditionOperators<T, T, T> => Add(a, b);

                public sealed class Number : IAdditionOperators<Number, Number, Number>
                {
                    public int Value { get; }
                    public Number(int value) { Value = value; }
                    public static Number operator +(Number a, Number b)
                    {
                        trace = trace * 10 + 3;
                        return new Number(a.Value + b.Value);
                    }
                    public static Number operator checked +(Number a, Number b)
                    {
                        trace = trace * 10 + 4;
                        return new Number(a.Value + b.Value + 1);
                    }
                }

                public sealed class UncheckedNumber : IAdditionOperators<UncheckedNumber, UncheckedNumber, UncheckedNumber>
                {
                    public int Value { get; }
                    public UncheckedNumber(int value) { Value = value; }
                    public static UncheckedNumber operator +(UncheckedNumber a, UncheckedNumber b)
                        => new UncheckedNumber(a.Value + b.Value);
                }

                private static Number Read(int value) { trace = trace * 10 + value; return new Number(value); }

                public static bool Run()
                {
                    trace = 0;
                    var authored = Forward(Read(1), Read(2));
                    var checkedAuthored = CheckedAdd(Read(1), Read(2));
                    var wraps = Add(int.MaxValue, 1) == int.MinValue && Add(long.MaxValue, 1L) == long.MinValue;
                    var rounds = Add(16777216f, 1f) == 16777216f;
                    var fallback = CheckedAdd(new UncheckedNumber(2), new UncheckedNumber(3));
                    return authored.Value == 3 && checkedAuthored.Value == 4 && fallback.Value == 5
                        && trace == 123124 && wraps && rounds;
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions);
        var oracle = CSharpCompilation.Create("GenericWitnessOracle", [tree],
            TestMetadataReferences.Net11, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = oracle.Emit(image);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        image.Position = 0;
        var context = new AssemblyLoadContext("generic-witness-oracle", isCollectible: true);
        try
        {
            var expected = (bool)context.LoadFromStream(image).GetType("M")!.GetMethod("Run")!.Invoke(null, null)!;
            Assert.IsTrue(expected);
            await Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, source, null,
                Expected: expected ? "true" : "false"));
        }
        finally
        {
            context.Unload();
        }
    }

    [TestMethod]
    public Task ConstrainedGenericUnusedOperators_PreserveClosedCallsAndMethodGroups()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System;
            using System.Numerics;
            public static class M
            {
                private static T Identity<T>(T value) where T : IAdditionOperators<T, T, T> => value;
                private static T First<T>(T value, int remaining) where T : IAdditionOperators<T, T, T>
                    => remaining == 0 ? Identity(value) : Second(value, remaining - 1);
                private static T Second<T>(T value, int remaining) where T : IAdditionOperators<T, T, T>
                    => First(value, remaining);

                public static bool Run()
                {
                    Func<int, int> identity = Identity<int>;
                    Func<int, int, int> first = First<int>;
                    return identity(17) == 17 && first(21, 3) == 21 && First(3m, 2) == 3m;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public Task ConstrainedGenericAddition_PropagatesDemandThroughRecursiveForwarders()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System.Numerics;
            public static class M
            {
                private static T First<T>(T a, T b, int remaining) where T : IAdditionOperators<T, T, T>
                    => remaining == 0 ? a + b : Second(a, b, remaining - 1);
                private static T Second<T>(T a, T b, int remaining) where T : IAdditionOperators<T, T, T>
                    => First(a, b, remaining);

                public static int Run() => Second(17, 23, 3);
            }
            """, null, Expected: "40"));

    [TestMethod]
    public Task ConstrainedGenericAddition_CheckedOverflowThrows()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System.Numerics;
            public static class M
            {
                private static T Add<T>(T a, T b) where T : IAdditionOperators<T, T, T> => checked(a + b);
                public static int Run() => Add(int.MaxValue, 1);
            }
            """, null, Error: "OverflowException"));

    [TestMethod]
    public Task ConstrainedGenericAddition_MethodGroupReportsTheAuthoredReference()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(30, """
            using System;
            using System.Numerics;
            public static class M
            {
                private static T Add<T>(T a, T b) where T : IAdditionOperators<T, T, T> => a + b;
                public static Func<int, int, int> Run() => Add<int>;
            }
            """, "require a direct call"));

    [TestMethod]
    public Task SourceCheckedOperators_UseTheBoundCheckedDeclarations()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(60, """
            public static class M
            {
                public sealed class Number
                {
                    public static int operator +(Number a, Number b) => 1;
                    public static int operator checked +(Number a, Number b) => 2;
                    public static int operator -(Number value) => 3;
                    public static int operator checked -(Number value) => 4;
                    public static explicit operator int(Number value) => 5;
                    public static explicit operator checked int(Number value) => 6;
                }

                public static int Run()
                {
                    var value = new Number();
                    return (value + value) + checked(value + value) * 10 +
                        (-value) * 100 + checked(-value) * 1000 +
                        ((int)value) * 10000 + checked((int)value) * 100000;
                }
            }
            """, null, Expected: "654321"));
}
