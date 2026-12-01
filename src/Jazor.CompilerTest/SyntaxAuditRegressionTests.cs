using Acornima;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    [DataRow("void D(ref int value)", "'ref' parameter 'value'")]
    [DataRow("void D(out int value)", "'out' parameter 'value'")]
    [DataRow("void D(in int value)", "'in' parameter 'value'")]
    [DataRow("void D(ref readonly int value)", "'ref readonly' parameter 'value'")]
    [DataRow("ref int D()", "by-reference returns ('ref')")]
    [DataRow("ref readonly int D()", "by-reference returns ('ref readonly')")]
    public async Task ByReferenceEventSignature_ReportsEventIdentifier(string signature, string reason)
    {
        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(() => Compile($$"""
            public delegate {{signature}};

            public static class M
            {
                public class Publisher
                {
                    public event D? Changed;
                }
            }
            """));

        Assert.AreEqual(SymbolKind.Event, error.Kind);
        Assert.AreEqual("syntax-audit.cs", error.SourceLocation.SourceTree!.FilePath);
        Assert.AreEqual("Changed", error.SourceLocation.SourceTree.GetText().ToString(error.SourceLocation.SourceSpan));
        Assert.Contains(reason, error.Message);
    }

    [TestMethod]
    public void ByReferenceEvent_ClrSharesAliasedLocationsAndStopsAfterThrow()
    {
        var publisher = new RefEventPublisher();
        int value = 3;
        int observedBySecond = 0;
        int thirdCalls = 0;
        var failure = new InvalidOperationException("second handler failed");
        publisher.Changed += (ref int left, ref int right) =>
        {
            left += 2;
            right *= 3;
        };
        publisher.Changed += (ref int left, ref int right) =>
        {
            observedBySecond = left;
            right += 4;
            throw failure;
        };
        publisher.Changed += (ref int left, ref int right) => thirdCalls++;

        var thrown = Assert.ThrowsExactly<InvalidOperationException>(() => publisher.RaiseAliased(ref value));

        Assert.AreSame(failure, thrown);
        Assert.AreEqual(15, observedBySecond);
        Assert.AreEqual(19, value);
        Assert.AreEqual(0, thirdCalls);
    }

    [TestMethod]
    public Task ValueReturningEvent_ReturnsLastSnapshotResultAndEvaluatesArgumentOnce()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(71, """
            public static class M
            {
                public class Publisher
                {
                    public event System.Func<int, int>? Requested;
                    public int Trace;

                    public int? Raise() => Requested?.Invoke(ReadArgument());

                    public void Subscribe()
                    {
                        Requested += First;
                        Requested += Last;
                    }

                    private int ReadArgument()
                    {
                        Trace = Trace * 10 + 1;
                        return 7;
                    }

                    private int First(int value)
                    {
                        Trace = Trace * 10 + 2;
                        Requested -= Last;
                        return value + 1;
                    }

                    private int Last(int value)
                    {
                        Trace = Trace * 10 + 3;
                        return value * 2;
                    }
                }

                public static bool Run()
                {
                    var publisher = new Publisher();
                    if (publisher.Raise() != null || publisher.Trace != 0) return false;
                    publisher.Subscribe();
                    if (publisher.Raise() != 14 || publisher.Trace != 123) return false;
                    return publisher.Raise() == 8 && publisher.Trace == 12312;
                }
            }
            """, null, Expected: "true"));

    private sealed class RefEventPublisher
    {
        public delegate void Handler(ref int left, ref int right);

        public event Handler? Changed;

        public void RaiseAliased(ref int value) => Changed?.Invoke(ref value, ref value);
    }

    [TestMethod]
    [DataRow("Match(object value)", "(1, 2)")]
    [DataRow("Match(object value)", "()")]
    [DataRow("Match(System.Runtime.CompilerServices.ITuple value)", "(1, 2)")]
    [DataRow("Match<T>(T value) where T : System.Runtime.CompilerServices.ITuple", "(1, 2)")]
    public async Task RuntimeTuplePattern_ReportsAuthoredPattern(string signature, string pattern)
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() =>
            Compile($"public static class M {{ public static bool {signature} => value is {pattern}; }}"));
        Assert.AreEqual(OperationKind.RecursivePattern, error.Kind);
        Assert.AreEqual("syntax-audit.cs", error.SourceLocation.SourceTree!.FilePath);
        Assert.AreEqual(pattern, error.SourceLocation.SourceTree.GetText().ToString(error.SourceLocation.SourceSpan));
        Assert.Contains("System.Runtime.CompilerServices.ITuple", error.Message);
        Assert.Contains("Deconstruct", error.Message);
    }

    [TestMethod]
    public async Task BoxedPositionalPattern_ReportsExplicitTupleTypeAtPattern()
    {
        const string pattern = "System.ValueTuple<int, int>(1, 2)";
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() =>
            Compile($"public static class M {{ public static bool Match(object value) => value is {pattern}; }}"));
        Assert.AreEqual(pattern, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
        Assert.Contains("tuple-typed value", error.Message);
    }

    [TestMethod]
    public Task BoundPositionalPatterns_EvaluateTupleAndDeconstructInputsInOrder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(90, """
            public static class M
            {
                private static int trace;
                private static void Mark(int step) { trace = trace * 10 + step; }
                private static (int Left, int Right) ReadTuple() { Mark(1); return (2, 3); }
                private static Point ReadPoint() { Mark(2); return new Point(); }
                public class Point
                {
                    public void Deconstruct(out int x, out int y) { Mark(3); x = 2; y = 3; }
                    public int Value { get { Mark(4); return 5; } }
                }
                private static bool MatchNullable((int Left, int Right)? value) => value is (2, 3);
                private static bool MatchPoint<T>(T value) where T : Point => value is (2, 3);
                private static bool MatchObject(object value) => value is Point(2, 3);
                public static bool Run()
                {
                    var tuple = ReadTuple();
                    if (tuple is not System.ValueTuple<int, int>(2, 3) || !MatchNullable(tuple) || MatchNullable(null)) return false;
                    if (ReadPoint() is not (2, 3) { Value: 5 } || trace != 1234) return false;
                    trace = 0;
                    if (ReadPoint() is (0, 3) { Value: 5 } || trace != 23) return false;
                    trace = 0;
                    return MatchPoint(ReadPoint()) && trace == 23 &&
                        !MatchObject(tuple) && MatchObject(ReadPoint()) && trace == 2323;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public void IntegralBoundaries_MatchClrResultsAndExceptions()
        => NumericAuditOracle.AssertBoundaries();

    [TestMethod]
    public Task NamedBaseArguments_PreserveOrderDefaultsAndConstructorSelection()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(44, """
            public static class M
            {
                private static int trace;
                private static int Mark(int value) { trace = trace * 10 + value; return value; }
                public class Base
                {
                    public int Code;
                    public Base(int first, int middle = 7, int last = 8)
                    { Mark(4); Code = first * 100 + middle * 10 + last; }
                    public Base(string first) { Mark(9); }
                }
                public class Derived : Base
                {
                    public Derived(int value) : base(last: Mark(3), first: Mark(value)) { Mark(5); }
                    public Derived() : base(Mark(2), middle: Mark(1)) { Mark(6); }
                }
                public class Primary(int value) : Base(last: Mark(value), first: Mark(1))
                {
                    public int Original => value;
                }
                public class OptionalBase
                {
                    public int Code;
                    private OptionalBase() { Code = -1; }
                    protected OptionalBase(int code = 7) { Code = code; }
                }
                public class ImplicitCall : OptionalBase { public ImplicitCall() { } }
                public class Synthesized : OptionalBase { }
                public class PrimaryImplicit(int extra) : OptionalBase { public int Extra => extra; }
                public static bool Run()
                {
                    var reversed = new Derived(1);
                    if (trace != 3145 || reversed.Code != 173) return false;
                    trace = 0;
                    var mixed = new Derived();
                    if (trace != 2146 || mixed.Code != 218) return false;
                    trace = 0;
                    var primary = new Primary(2);
                    return trace == 214 && primary.Code == 172 && primary.Original == 2 &&
                        new ImplicitCall().Code == 7 && new Synthesized().Code == 7 && new PrimaryImplicit(1).Code == 7;
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    [DataRow("public static System.Type Run() => Token<int>(); private static System.Type Token<T>() => typeof(T);", "typeof(T)", "generic type parameters are erased")]
    [DataRow("public static System.Type Run() => Forward<int>(); private static System.Type Forward<T>() => Token<T>(); private static System.Type Token<U>() => typeof(U);", "typeof(U)", "generic type parameters are erased")]
    [DataRow("public static System.Type Run() => typeof(Payload); public record Payload(int Value);", "typeof(Payload)", "structural lowering")]
    [DataRow("public static System.Type Run() => typeof((int, string));", "typeof((int, string))", "stable runtime type token")]
    [DataRow("public static System.Type Run() => typeof(IContract); public interface IContract { }", "typeof(IContract)", "stable runtime type token")]
    [DataRow("public static System.Type Run() => typeof(System.DateTime);", "typeof(System.DateTime)", "internal value carrier")]
    [DataRow("public static System.Type Run() => typeof(int?);", "typeof(int?)", "stable runtime type token")]
    [DataRow("public static System.Type Run() => typeof(Choice); public enum Choice { A }", "typeof(Choice)", "stable runtime type token")]
    [DataRow("public static System.Type Run() => typeof(M);", "typeof(M)", "stable runtime type token")]
    [DataRow("public static System.Type Run() => typeof(object);", "typeof(object)", "stable runtime type token")]
    [DataRow("public static System.Type Run() => typeof(void);", "typeof(void)", "stable runtime type token")]
    public async Task TypeOfErasedTarget_ReportsAuthoredExpression(string members, string expression, string message)
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(
            () => Compile("public static class M { " + members + " }"));
        Assert.AreEqual(OperationKind.TypeOf, error.Kind);
        StringAssert.Contains(error.Message, message, StringComparison.Ordinal);
        Assert.AreEqual(expression, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("string", "String")]
    [DataRow("decimal", "Number")]
    [DataRow("long", "BigInt")]
    [DataRow("bool", "Boolean")]
    [DataRow("System.Collections.Generic.Dictionary<string, int>", "Map")]
    [DataRow("System.Collections.Generic.HashSet<int>", "Set")]
    public async Task ConcreteTypeTokens_EmitTheMappedConstructor(string type, string constructor)
    {
        var script = await Compile($$"""
            public static class M
            {
                public static System.Type Run() => typeof({{type}});
            }
            """);

        StringAssert.Contains(script, $"return {constructor};", StringComparison.Ordinal);
    }

    [TestMethod]
    public Task ConcreteTypeTokens_PreserveConstructorIdentityThroughGenericForwarding()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(25, """
            public static class M
            {
                public class Box { }
                private static T Forward<T>(T value) => value;
                public static bool Run()
                {
                    var token = Forward<System.Type>(typeof(Box));
                    return object.ReferenceEquals(token, typeof(Box)) &&
                        !object.ReferenceEquals(token, typeof(string)) &&
                        token.Name == "Box";
                }
            }
            """, null, Expected: "true"));

    [TestMethod]
    public async Task NestedDelegateDeclarations_EraseAndPreserveLambdaAndMethodGroupCalls()
    {
        const string source = """
            public static class M
            {
                public delegate TResult ModuleCallback<T, TResult>(T value);

                public class Box
                {
                    public delegate int MemberCallback(int value);
                    private int total;
                    private int Add(int value) => total += value;
                    public int Read()
                    {
                        MemberCallback add = Add;
                        return add(2) * 10 + add.Invoke(3);
                    }
                }

                public static int Run()
                {
                    int calls = 0;
                    ModuleCallback<int, int> next = value => value + ++calls;
                    return next(2) * 1000 + next.Invoke(3) * 100 + new Box().Read();
                }
            }
            """;

        var script = await Compile(source);
        Assert.DoesNotContain("ModuleCallback", script, StringComparison.Ordinal);
        Assert.DoesNotContain("MemberCallback", script, StringComparison.Ordinal);
        await Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(59, source, null, Expected: "3525"));
    }

    [TestMethod]
    [DataRow("ref")]
    [DataRow("ref readonly")]
    public async Task ByReferenceLambdaCapturingStorage_ReportsAuthoredLambda(string refKind)
    {
        var source = $$"""
            public static class M
            {
                public delegate {{refKind}} int D();
                public static int Run()
                {
                    var cell = new int[1];
                    D d = () => ref cell[0];
                    return d();
                }
            }
            """;
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile(source));
        Assert.AreEqual(OperationKind.AnonymousFunction, error.Kind);
        StringAssert.Contains(error.Message, "by-reference returns", StringComparison.Ordinal);
        Assert.AreEqual("() => ref cell[0]", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("ref", "return callback() + callback();", "callback()")]
    [DataRow("ref readonly", "return callback.Invoke() + callback();", "callback.Invoke()")]
    [DataRow("ref", "callback() = 2; return 0;", "callback()")]
    public async Task ByReferenceDelegateInvocation_ReportsAuthoredCall(string refKind, string body, string expression)
    {
        var source = $$"""
            public static class M
            {
                public delegate {{refKind}} int D();
                public static int Run(D callback) { {{body}} }
            }
            """;
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile(source));
        Assert.AreEqual(OperationKind.Invocation, error.Kind);
        StringAssert.Contains(error.Message, "Delegates with by-reference returns", StringComparison.Ordinal);
        Assert.AreEqual(expression, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("=> slot.Read;")]
    [DataRow("{ return slot.Read; }")]
    public async Task ByReferenceDelegateMethodGroup_ReportsAuthoredBinding(string body)
    {
        var source = $$"""
            public static class M
            {
                public interface ISlot { ref int Read(); }
                public delegate ref int D();
                public static D Run(ISlot slot) {{body}}
            }
            """;
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile(source));
        Assert.AreEqual(OperationKind.MethodReference, error.Kind);
        StringAssert.Contains(error.Message, "Delegates with by-reference returns", StringComparison.Ordinal);
        Assert.AreEqual("slot.Read", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("int* Run() { int value = 2; return &value; }", "&value")]
    [DataRow("int* Run(Pair pair) => &pair.Value;", "&pair.Value")]
    [DataRow("int* Run(int* p, int offset) => p + offset;", "p + offset")]
    [DataRow("int* Run(int offset, int* p) => offset + p;", "offset + p")]
    [DataRow("long Run(int* p, int* start) => p - start;", "p - start")]
    [DataRow("bool Run(int* p, int* end) => p < end;", "p < end")]
    [DataRow("void Run(int* p) { p += 2; }", "p += 2")]
    [DataRow("void Run(int* p) { p--; }", "p--")]
    [DataRow("long Run(int* p) => (long)p;", "(long)p")]
    [DataRow("int* Run(long address) => (int*)address;", "(int*)address")]
    [DataRow("int* Run(int* p) => p;", "p")]
    [DataRow("delegate*<int> Run(delegate*<int> p) => p;", "p")]
    [DataRow("bool Run(delegate* unmanaged<int> p) => p == null;", "p == null")]
    public async Task PointerValue_ReportsAuthoredExpression(string method, string expression)
    {
        var source = $$"""
            public struct Pair { public int Value; }
            public static class M { public static unsafe {{method}} }
            """;
        var error = await Assert.ThrowsAsync<OperationTransformationException>(() => Compile(source));
        Assert.AreEqual(expression, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
        StringAssert.Contains(error.Message, "address", StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    [DataRow("new Box(value)", "public static object Run(dynamic value) => new Box(value);", OperationKind.DynamicObjectCreation, "Dynamic object creation")]
    [DataRow("value.Value", "public static object Run(dynamic value) => value.Value;", OperationKind.DynamicMemberReference, "Dynamic member references")]
    [DataRow("value.Value", "public static void Run(dynamic value) { value.Value = 1; }", OperationKind.DynamicMemberReference, "Dynamic member references")]
    [DataRow("value.Missing", "public static object Run(dynamic value) => value.Missing;", OperationKind.DynamicMemberReference, "Dynamic member references")]
    [DataRow("value.Read(1)", "public static object Run(dynamic value) => value.Read(1);", OperationKind.DynamicInvocation, "Dynamic method invocations")]
    [DataRow("box.Read(value)", "public static object Run(Box box, dynamic value) => box.Read(value);", OperationKind.DynamicInvocation, "Dynamic method invocations")]
    [DataRow("value[1]", "public static object Run(dynamic value) => value[1];", OperationKind.DynamicIndexerAccess, "Dynamic indexer access")]
    [DataRow("value[1]", "public static void Run(dynamic value) { value[1] = 2; }", OperationKind.DynamicIndexerAccess, "Dynamic indexer access")]
    [DataRow("value[i++, i++]", "public static object Run(dynamic value) { var i = 0; return value[i++, i++]; }", OperationKind.DynamicIndexerAccess, "Dynamic indexer access")]
    [DataRow("pointer(1)", "public static unsafe int Run(delegate* managed<int, int> pointer) => pointer(1);",
        OperationKind.FunctionPointerInvocation, "Function pointer invocation")]
    [DataRow("pointer(1)", "public static unsafe int Run(delegate* unmanaged<int, int> pointer) => pointer(1);",
        OperationKind.FunctionPointerInvocation, "Function pointer invocation")]
    [DataRow("&Target", "public static unsafe delegate*<int, int> Run() => &Target;",
        OperationKind.AddressOf, "Address of operator")]
    [DataRow("&NativeTarget", "public static unsafe delegate* unmanaged<int, int> Run() => &NativeTarget;",
        OperationKind.AddressOf, "Address of operator")]
    public async Task RuntimeBinding_ReportsAuthoredExpression(string expression, string declaration,
        OperationKind kind, string message)
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile(RuntimeBindingModule(declaration)));
        Assert.AreEqual(kind, error.Kind);
        StringAssert.Contains(error.Message, message, StringComparison.Ordinal);
        Assert.AreEqual("syntax-audit.cs", error.SourceLocation.SourceTree!.FilePath);
        Assert.AreEqual(expression, error.SourceLocation.SourceTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public Task TypedConstructorMemberIndexerAndDelegates_PreserveEvaluationOrder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(8, RuntimeBindingModule("""
            public static int Run()
            {
                var box = new Box(1);
                box.Value += 1;
                var i = 0;
                var indexed = box[i++, i++];
                System.Func<int, int> read = box.Read;
                System.Action update = () => { box.Value = 4; };
                update();
                return indexed * 1000 + i * 100 + read(3) * 10 + box.Value;
            }
            """), null, Expected: "3274"));

    private static string RuntimeBindingModule(string declaration) => $$"""
        public static class M
        {
            public class Box
            {
                public int Value { get; set; }
                public Box(int value) { Value = value; }
                public int Read(int value) => Value + value;
                public int this[int left, int right] => Value + left * 10 + right;
            }

            private static int Target(int value) => value;
            [System.Runtime.InteropServices.UnmanagedCallersOnly]
            private static int NativeTarget(int value) => value;
            {{declaration}}
        }
        """;

    public static IEnumerable<TestDataRow<AuditCase>> ProtocolCases
    {
        get
        {
            foreach (var (name, body, expected, failure) in new (string, string, string, string?)[]
            {
                ("distinct-out-locals", "int a; int b; Set(out a,out b); return a+b;", "3", null),
                ("declared-out-locals", "Set(out var a,out var b); return a+b;", "3", null),
                ("local-and-field", "int a=0; var holder=new H(); Set(out a,out holder.A); return a+holder.A;", "3", null),
                ("local-and-element", "int a=0; var items=new int[1]; Set(out a,out items[0]); return a+items[0];", "3", null),
                ("distinct-fields", "var holder=new H(); Set(out holder.A,out holder.B); return holder.A+holder.B;", "3", null),
                ("distinct-elements", "var items=new int[2]; Set(out items[0],out items[1]); return items[0]+items[1];", "3", null),
                ("distinct-rectangular-elements", "var items=new int[1,2]; Set(out items[0,0],out items[0,1]); return items[0,0]+items[0,1];", "3", null),
                ("different-array-ranks", "var a=new int[1];var b=new int[1,1];Set(out a[0],out b[0,0]);return a[0]+b[0,0];", "3", null),
                ("field-and-element", "var holder=new H(); var items=new int[1]; Set(out holder.A,out items[0]); return holder.A+items[0];", "3", null),
                ("element-and-field", "var holder=new H(); var items=new int[1]; Set(out items[0],out holder.A); return holder.A+items[0];", "3", null),
                ("element-and-local", "var items=new int[1]; int a=0; Set(out items[0],out a); return items[0]+a;", "3", null),
                ("discard-out", "Set(out _,out var a); return a;", "2", null),
                ("repeated-fields", "var holder=new H(); Set(out holder.A,out holder.A); return holder.A;", "0", "aliased ref/out"),
                ("overlapping-elements", "var items=new int[2]; int index=0; Set(out items[0],out items[index]); return items[0];", "0", "aliased ref/out"),
                ("unknown-first-element", "var items=new int[2]; int index=0; Set(out items[index],out items[0]); return items[0];", "0", "aliased ref/out"),
                ("identical-elements", "var items=new int[2]; Set(out items[0],out items[0]); return items[0];", "0", "aliased ref/out"),
                ("possibly-aliased-fields", "var a=new H(); var b=a; Set(out a.A,out b.A); return a.A;", "0", "aliased ref/out"),
            })
                yield return new(new AuditCase(42, $$"""
                    public static class M
                    {
                        public class H { public int A; public int B; }
                        private static void Set(out int a,out int b) { a=1; b=2; }
                        public static int Run() { {{body}} }
                    }
                    """, failure, Expected: expected)) { DisplayName = "Ref/out boundary: " + name };

            foreach (var (name, source, failure, arguments, expected) in new (string, string, string?, string, string)[]
            {
                ("value-parameters", "private static int Call(int a,int b){Set(out a,out b);return a+b;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run()=>Call(0,0);", null,"[]","3"),
                ("parameter-and-local", "private static int Call(int a){int b;Set(out a,out b);return a+b;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run()=>Call(0);", null,"[]","3"),
                ("parameter-and-field", "public class H{public int A;}private static int Call(int a){var h=new H();Set(out a,out h.A);return a+h.A;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run()=>Call(0);", null,"[]","3"),
                ("value-and-reference-parameter", "private static int Call(int a,ref int b){Set(out a,out b);return a+b;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run(){int a=0;return Call(0,ref a);}", null,"[]","3"),
                ("reference-and-value-parameter", "private static int Call(ref int a,int b){Set(out a,out b);return a+b;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run(){int a=0;return Call(ref a,0);}", null,"[]","3"),
                ("element-and-reference-parameter", "private static void Call(int[]items,ref int a){Set(out items[0],out a);}private static void Set(out int a,out int b){a=1;b=2;}public static int Run(){var a=new int[1];Call(a,ref a[0]);return a[0];}", "aliased ref/out","[]","0"),
                ("field-and-reference-parameter", "public class H{public int A;}private static H holder=new H();private static void Call(ref int a){Set(out holder.A,out a);} private static void Set(out int a,out int b){a=1;b=2;}public static int Run(){Call(ref holder.A);return holder.A;}", "aliased ref/out","[]","0"),
                ("repeated-value-parameter", "private static int Call(int a){Set(out a,out a);return a;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run()=>Call(0);", "aliased ref/out","[]","0"),
                ("byref-parameter-and-local", "private static int Call(ref int a){int b;Set(out a,out b);return a+b;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run(){int a=0;return Call(ref a);}", null,"[]","3"),
                ("captured-local-and-reference", "private static void Set(out int a,out int b){a=1;b=2;} public static int Run(){int a=0;void Call(ref int b){Set(out a,out b);}Call(ref a);return a;}", "aliased ref/out","[]","0"),
                ("byref-parameters", "private static int Call(ref int a,ref int b){Set(out a,out b);return a+b;} private static void Set(out int a,out int b){a=1;b=2;} public static int Run(){int a=0,b=0;return Call(ref a,ref b);}", "aliased ref/out","[]","0"),
                ("dynamic-right-operand", "public static object Run(dynamic a)=>1+a;", "runtime binder","[]","0"),
                ("dynamic-null-operand", "public static bool Run(dynamic a)=>null==a;", "runtime binder","[]","0"),
                ("dynamic-negation", "public static object Run(dynamic a)=>-a;", "runtime binder","[]","0"),
                ("dynamic-compound", "public static object Run(dynamic a){a+=1;return a;}", "runtime binder","[]","0"),
                ("dynamic-right-compound", "public static int Run(dynamic a){int b=1;b+=a;return b;}", "runtime binder","[]","0"),
                ("dynamic-pass-through", "public static object Run(dynamic a)=>a;", null,"[7]","7"),
                ("delegate-compound", "public static int Run(){int value=0;System.Action a=()=>value=value*10+1,b=()=>value=value*10+2;a+=b;a();return value;}", null,"[]","12"),
                ("generic-auto-property", "public class G<T>{public static int Value{get;set;}} public static int Run()=>G<int>.Value;", "Static storage","[]","0"),
                ("generic-constant", "public class G<T>{public const int Value=7;} public static int Run()=>G<int>.Value;", null,"[]","7"),
                ("generic-computed-property", "public class G<T>{public static int Value=>7;} public static int Run()=>G<int>.Value;", null,"[]","7"),
                ("generic-accessor-expression", "public class G<T>{public static int Value{get=>7;}} public static int Run()=>G<int>.Value;", null,"[]","7"),
                ("generic-accessor-body", "public class G<T>{public static int Value{get{return 7;}}} public static int Run()=>G<int>.Value;", null,"[]","7"),
                ("ref-local-function", "private static int field;public static int Run(){ref int Ref()=>ref field;return Ref();}", "ref returns","[]","0"),
                ("readonly-ref-return", "private static int field;public static ref readonly int Read()=>ref field;public static int Run()=>Read();", "ref returns","[]","0"),
                ("ref-parameter-reassignment", "private static void Set(ref int a,ref int b){a=ref b;} public static int Run(){int a=0,b=1;Set(ref a,ref b);return a;}", "Reference aliases","[]","0"),
                ("conditional-ref-target", "public static int Run(bool flag){int a=0,b=1;(flag?ref a:ref b)=3;return a;}", "Reference aliases","[]","0"),
                ("static-interface-property", "public interface I{static abstract int X{get;}}private static int Read<T>()where T:I=>T.X;public static int Run()=>0;", "Static abstract","[]","0"),
                ("default-interface-property", "public interface I{int X=>1;}public class C:I{}public static int Run()=>((I)new C()).X;", "Default interface","[]","0"),
                ("boxed-interface-numeric", "public static bool Run(){System.IComparable number=1;return number is int;}", null,"[]","true"),
                ("boxed-dynamic-numeric", "public static bool Run(){dynamic number=1;return number is double;}", null,"[]","false"),
                ("boxed-enum-numeric", "public enum E{A=1}public static bool Run(){object number=E.A;return number is int;}", null,"[]","false"),
                ("boxed-string-numeric", "public static bool Run(){object value=\"text\";return value is int;}", null,"[]","false"),
                ("boxed-null-numeric", "public static bool Run(){object value=null;return value is long;}", null,"[]","false"),
                ("boxed-nullable-numeric-present", "public static bool Run(int? value){object boxed=value;return boxed is int;}", null,"[0]","true"),
                ("boxed-nullable-numeric-absent", "public static bool Run(int? value){object boxed=value;return boxed is int;}", null,"[null]","false"),
                ("boxed-known-nullable", "public static bool Run(){int? number=1;object boxed=number;return boxed is int;}", null,"[]","true"),
                ("boxed-loop-write", "public static bool Run(){object value=1;bool result=false;for(int i=0;i<2;i++){result=value is int;value=\"text\";}return result;}", "CLR boxing identities","[]","false"),
                ("boxed-tuple-write", "public static bool Run(){object value=1;int other=0;(other,(value,_))=(0,(2.0,0));return value is int;}", "CLR boxing identities","[]","false"),
                ("boxed-loop-tuple-write", "public static bool Run(){object value=1;int other=0;bool result=false;for(int i=0;i<2;i++){result=value is int;(other,(value,_))=(0,(2.0,0));}return result;}", "CLR boxing identities","[]","false"),
                ("boxed-unrelated-tuple-declaration", "public static bool Run(){object value=1;var (first,second)=(1,2);return value is int;}", null,"[]","true"),
                ("boxed-type-parameter", "public static bool Run<T>(T number){object value=number;return value is int;}", "CLR boxing identities","[]","false"),
                ("nested-boxed-numeric", "public class C{public object Value{get;set;}}public static bool Run(C value)=>value is {Value:int number};", "CLR boxing identities","[]","false"),
                ("nested-boxed-recursive-numeric", "public class C{public object Value{get;set;}}public static bool Run(C value)=>value is {Value:int { }};", "CLR boxing identities","[]","false"),
                ("record-expression-constructor", "public record R{public int X;public R(int x)=>X=x;}public static int Run()=>new R(1).X;", "constructor body","[]","0"),
                ("record-initializer-constructor", "public record R(int X){public R():this(7){}}public static int Run()=>new R().X;", "constructor body","[]","0"),
                ("record-empty-constructor", "public record R{public R(){}}public static int Run(){new R();return 7;}", null,"[]","7"),
                ("explicit-interface-property", "public interface I{int X{get;}}public class C:I{int I.X=>1;}public static int Run()=>((I)new C()).X;", "Explicit interface","[]","0"),
            })
                yield return new(new AuditCase(0, "public static class M {" + source + "}", failure, arguments, expected)) { DisplayName = "Protocol boundary: " + name };
        }
    }

    [TestMethod]
    [DynamicData(nameof(ProtocolCases))]
    public Task ProtocolBoundaries_KeepSafeCallsAndRejectUnimplementedSemantics(AuditCase test)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(test);

    [TestMethod]
    public Task ArrayDefaults_KeepIndependentElementsAndDimensionOrder()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(102, """
            public static class M
            {
                private static int trace;
                private static int Dimension(int value) { trace=trace*10+value; return value; }
                public static int Run()
                {
                    var matrix=new int[Dimension(2),Dimension(3)];
                    matrix[0,0]=1;
                    var tuples=new (int Count,string Name)[2];
                    tuples[0].Count=7;
                    var strings=new string[1];
                    var booleans=new bool[1];
                    var longs=new long[1];
                    return strings[0]==null && !booleans[0] && longs[0]==0 && tuples[1].Name==null
                        ? trace*100+matrix[0,0]*10+matrix[1,0]+tuples[1].Count : -1;
                }
            }
            """, null, Expected: "2310"));

    [TestMethod]
    public Task ModuleDefaults_AreVisibleBeforeAuthoredInitializers()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(103, """
            public static class M
            {
                public static int Observed=Read();
                public static int Value=7;
                public static bool Flag;
                public static string Text;
                public static int? Optional;
                private static int Read()=>!Flag && Text==null && Optional==null ? Value : -1;
                public static int Run()=>Observed*10+Value;
            }
            """, null, Expected: "7"));

    [TestMethod]
    public Task BoxedNumericIdentity_PreservesConversionsAndSideEffects()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(107, """
            public static class M
            {
                private static int reads;
                private static double Read() { reads++; return 1; }
                public static int Run()
                {
                    double number = 1;
                    object boxed = number;
                    bool exact = boxed is double;
                    bool wrong = ((object)(double)1) is int;
                    bool sideEffect = ((object)Read()) is int;
                    object empty = null;
                    bool nullMatch = empty is int;
                    return (exact && !wrong && !sideEffect && !nullMatch) ? reads : -1;
                }
            }
            """, null, Expected: "1"));

    [TestMethod]
    [DataRow("[3]", "15")]
    [DataRow("[4n]", "102")]
    [DataRow("[\"text\"]", "2")]
    [DataRow("[null]", "2")]
    public Task HostNumericPatterns_UseDeclaredJavaScriptDomains(string arguments, string expected)
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(107, """
            public static class M
            {
                private static int reads;
                private static object Read(object value) { reads++; return value; }
                public static int Run(object value)
                {
                    var number = Read(value) is ECMAScript.Number n ? (int)n : 0;
                    var big = Read(value) is ECMAScript.BigInt ? 100 : 0;
                    var nested = new { Value = value } is { Value: ECMAScript.Number };
                    return number + big + reads + (nested ? 10 : 0);
                }
            }
            """, null, arguments, expected));

    [TestMethod]
    public Task StructuredPatternSwitch_PreservesBindingsContinueAndSingleEvaluation()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(136, """
            public static class M
            {
                private static int reads;
                private static int Read() { reads++; return 3; }
                public static int Run()
                {
                    int result = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        switch (Read())
                        {
                            case int number when number > 0:
                                if (i == 0) continue;
                                result += number;
                                break;
                            default: return -1;
                        }
                    }
                    return result * 10 + reads;
                }
            }
            """, null, Expected: "63"));

    [TestMethod]
    public Task StructuredPatternSwitch_PreservesReturnThroughFinallyAndAwaitedGuard()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(137, """
            using System.Threading.Tasks;
            public static class M
            {
                private static int trace;
                private static async Task<bool> Ready(int value) { await Task.CompletedTask; trace += value; return true; }
                private static async Task<int> Select()
                {
                    try
                    {
                        switch (4)
                        {
                            case int number when await Ready(number): return number;
                            default: return 0;
                        }
                    }
                    finally { trace += 10; }
                }
                public static async Task<int> Run() { var value = await Select(); return value * 100 + trace; }
            }
            """, null, Expected: "414"));

    [TestMethod]
    public Task StructuredPatternSwitch_PreservesYieldInTheGenerator()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(136, """
            using System.Collections.Generic;
            public static class M
            {
                private static IEnumerable<int> Values()
                {
                    switch (2)
                    {
                        case 0: yield break;
                        case > 0: yield return 3; break;
                        default: yield return 4; break;
                    }
                }
                public static int Run() { foreach(var value in Values()) return value; return 0; }
            }
            """, null, Expected: "3"));

    [TestMethod]
    public Task StructuredPatternSwitch_GroupedCasesReachTheSharedBody()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(136,
            "public static class M{public static int Run(int value){switch(value){case 0:case >0:return 3;default:return 4;}}}",
            null, "[0]", "3"));

    [TestMethod]
    public Task UsingExplicitDisposable_PreservesDispatchAndLifetime()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(78, """
            using System;

            public static class M
            {
                private static string trace = "";

                public sealed class Resource : IDisposable
                {
                    private readonly string name;

                    public Resource(string name) { this.name = name; }
                    public void Dispose() => trace += "public,";
                    void IDisposable.Dispose() => trace += name;
                }

                private static IDisposable Acquire(string name)
                {
                    trace += "acquire,";
                    return new Resource(name);
                }

                public class PublicBase : IDisposable { public void Dispose() => trace += "base,"; }
                public sealed class Hides : PublicBase { public new void Dispose() => trace += "hidden,"; }
                public sealed class Reimplements : PublicBase, IDisposable
                {
                    void IDisposable.Dispose() => trace += "derived,";
                }
                private static void CloseBase(PublicBase value) { using (value) { } }

                private static int Leave(bool throws)
                {
                    using var first = new Resource("first,");
                    using (Acquire("second,"))
                    {
                        trace += "body,";
                        if (throws) throw new Exception("body failure");
                        return 7;
                    }
                }

                public static string Run()
                {
                    using (IDisposable empty = null) { trace += "null body,"; }
                    CloseBase(new Hides());
                    CloseBase(new Reimplements());
                    using (IDisposable value = new Hides()) { }
                    var result = Leave(false);
                    trace += result + ",";
                    try { Leave(true); }
                    catch (Exception error) { trace += error.Message; }
                    return trace;
                }
            }
            """, null, Expected: "\"null body,base,derived,base,acquire,body,second,first,7,acquire,body,second,first,body failure\"",
            RuntimeModule: "IDisposableModule.js"));

    [TestMethod]
    public Task AwaitUsingExplicitAsyncDisposable_AwaitsReverseCleanupAndPropagatesRejection()
        => Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(new AuditCase(79, """
            using System;
            using System.Threading.Tasks;

            public static class M
            {
                private static string trace = "";

                public sealed class Resource : IAsyncDisposable
                {
                    async ValueTask IAsyncDisposable.DisposeAsync()
                    {
                        trace += "outer start,";
                        await Task.Yield();
                        trace += "outer done,";
                    }
                }

                public sealed class RejectingResource : IAsyncDisposable
                {
                    public ValueTask DisposeAsync()
                    {
                        trace += "public,";
                        return ValueTask.CompletedTask;
                    }

                    async ValueTask IAsyncDisposable.DisposeAsync()
                    {
                        trace += "inner start,";
                        await Task.Yield();
                        trace += "inner reject,";
                        throw new Exception("cleanup failure");
                    }
                }

                private static async Task Leave()
                {
                    await using var outer = new Resource();
                    IAsyncDisposable inner = new RejectingResource();
                    await using (inner)
                    {
                        trace += "body,";
                        throw new Exception("body failure");
                    }
                }

                public static async Task<string> Run()
                {
                    await using (IAsyncDisposable empty = null) { trace += "null body,"; }
                    await using (new RejectingResource()) { trace += "pattern body,"; }
                    try { await Leave(); }
                    catch (Exception error) { trace += error.Message; }
                    return trace;
                }
            }
            """, null, Expected: "\"null body,pattern body,public,body,inner start,inner reject,outer start,outer done,cleanup failure\"",
            RuntimeModule: "IAsyncDisposableModule.js"));

    public sealed record AuditCase(int Issue, string Source, string? Failure, string Arguments = "[]", string Expected = "null", string? Error = null, string? RuntimeModule = null);

    // The independently authored reproducers preserve the issue's observed behavior. Runtime
    // cases assert values/errors; unsupported protocols assert a source-aware deliberate failure.
    public static IEnumerable<TestDataRow<AuditCase>> Cases =>
    [
        new(new(9, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static object Run(dynamic x) => x + 1; } ", "runtime binder")) { DisplayName = "Issue 9: dynamic-binary" },
        new(new(10, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(dynamic x) => (int)x; } ", "runtime binder")) { DisplayName = "Issue 10: dynamic-conversion" },
        new(new(13, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static void Run(){System.Linq.Expressions.Expression<Func<int,int>> e=x=>x+1;} } ", "Expression tree")) { DisplayName = "Issue 13: expression-trees-local" },
        new(new(17, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static unsafe int Run(int* p) => *p; } ", "Pointer")) { DisplayName = "Issue 17: pointer-dereference" },
        new(new(18, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static unsafe int Run(int* p) => p[1]; } ", "Pointer")) { DisplayName = "Issue 18: pointer-index" },
        new(new(20, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static unsafe int Run(int[] x) { fixed(int* p = x) { return 1; } } } ", "Fixed statements")) { DisplayName = "Issue 20: fixed-statement" },
        new(new(28, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run() { G<int>.Value = 1; G<string>.Value = 2; return G<int>.Value; } } public class G<T> { public static int Value; }", "separate state")) { DisplayName = "Issue 28: generic-static-state" },
        new(new(29, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public interface I<T> where T:I<T>{static abstract T Create();} public static T Run<T>() where T:I<T> => T.Create(); } ", "Static abstract")) { DisplayName = "Issue 29: generic-interface-static" },
        new(new(32, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(int x) {return checked(x+1);} } ", null, "[2147483647]", "null", "OverflowException")) { DisplayName = "Issue 32: checked-integer-add" },
        new(new(33, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static byte Run(int x) {return checked((byte)x);} } ", null, "[256]", "null", "OverflowException")) { DisplayName = "Issue 33: checked-integer-cast" },
        new(new(34, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(int x){return unchecked(x+1);} } ", null, "[2147483647]", "-2147483648", null)) { DisplayName = "Issue 34: unchecked-arithmetic" },
        new(new(35, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(int x,int y)=>x/y; } ", null, "[3,2]", "1", null)) { DisplayName = "Issue 35: integer-division" },
        new(new(36, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(double x)=>(int)x; } ", null, "[1.7]", "1", null)) { DisplayName = "Issue 36: integer-cast" },
        new(new(37, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run() { int x=1; ref int r = ref x; r=2; return x; } } ", "Reference aliases")) { DisplayName = "Issue 37: ref-local" },
        new(new(38, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run() { int x=1,y=2; ref int r=ref x; r=ref y; r=3; return y; } } ", "Reference aliases")) { DisplayName = "Issue 38: ref-reassignment" },
        new(new(39, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(bool flag){int x=1,y=2;ref int r=ref(flag?ref x:ref y);r=3;return x;} } ", "Reference aliases")) { DisplayName = "Issue 39: ref-conditional" },
        new(new(40, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { private static int _value; public static ref int Get() {return ref _value;} public static int Run() { Get() = 2; return _value; } } ", "ref returns")) { DisplayName = "Issue 40: ref-return" },
        new(new(42, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Change(ref int a,ref int b){a=1;return b;}public static int Run(){int x=0;return Change(ref x,ref x);} } ", "aliased ref/out")) { DisplayName = "Issue 42: ref-parameter-aliasing-observable" },
        new(new(74, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(){int value=0;Action a=()=>value=value*10+1,b=()=>value=value*10+2;(a+b)();return value;} } ", null, "[]", "12")) { DisplayName = "Issue 74: delegate-combination" },
        new(new(76, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public interface I { int Read(); } public class C:I { int I.Read()=>1; } public static int Run()=>((I)new C()).Read(); } ", "Explicit interface")) { DisplayName = "Issue 76: explicit-interface" },
        new(new(77, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public interface I{int Read()=>1;} public class C:I{} public static int Run()=>((I)new C()).Read(); } ", "Default interface")) { DisplayName = "Issue 77: default-interface-method" },
        new(new(98, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public record R { public int Value {get;init;} public R(int value) {Value=value+1;} } public static int Run()=>new R(2).Value; } ", "constructor body")) { DisplayName = "Issue 98: record-custom-constructor" },
        new(new(99, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public record struct R(int X);public static int Run(){var a=new R(1);var b=a;b.X=2;return a.X;} } ", "Mutable record structs")) { DisplayName = "Issue 99: record-struct-copy" },
        new(new(102, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(){var values=new int[2];return values[1];} } ", null, "[]", "0", null)) { DisplayName = "Issue 102: array-default" },
        new(new(103, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Value;public static int Run()=>Value; } ", null, "[]", "0", null)) { DisplayName = "Issue 103: module-field-default" },
        new(new(104, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public sealed class C{public E GetEnumerator()=>new E();} public sealed class E{public int Current=>1;public bool MoveNext()=>false;} public static int Run(){foreach(var x in new C())return x;return 0;} } ", null, "[]", "0")) { DisplayName = "Issue 104: foreach-enumerator" },
        new(new(105, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public class C{public E GetAsyncEnumerator()=>new E();}public class E{public int Current=>1;public async Task<bool> MoveNextAsync(){await Task.CompletedTask;return false;}}public static async Task<int> Run(){await foreach(var x in new C())return x;return 0;} } ", null, "[]", "0")) { DisplayName = "Issue 105: async-foreach-custom-enumerator" },
        new(new(106, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static async Task<int> Run(){return await new C();} } public class C {public A GetAwaiter()=>new A();}public class A:System.Runtime.CompilerServices.INotifyCompletion{public bool IsCompleted=>true;public int GetResult()=>7;public void OnCompleted(Action callback)=>callback();}", "Custom C# awaiters")) { DisplayName = "Issue 106: custom-await-block" },
        new(new(107, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static bool Run(){object x=1;return x is double;} } ", null, "[]", "false", null)) { DisplayName = "Issue 107: box-unbox-type-test" },
        new(new(108, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static string Run(string? x)=>x!; } ", null, "[\"value\"]", "\"value\"", null)) { DisplayName = "Issue 108: nullable-suppression-expression-body" },
        new(new(130, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static object Run(dynamic x)=>!x; } ", "runtime binder")) { DisplayName = "Issue 130: dynamic-unary" },
        new(new(131, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static object Run(dynamic x)=>++x; } ", "runtime binder")) { DisplayName = "Issue 131: dynamic-update" },
        new(new(132, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(dynamic x){if(x)return 1;return 0;} } ", "runtime binder")) { DisplayName = "Issue 132: dynamic-condition" },
        new(new(136, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static int Run(int x){switch(x){case >0:return 1;default:return 2;}} } ", null, "[1]", "1", null)) { DisplayName = "Issue 136: return-pattern-switch" },
        new(new(137, "using System; using System.Collections.Generic; using System.Threading.Tasks; using ECMAScript; public static class M { public static async Task<int> Run(int x){var result=0;switch(x){case >0:await Task.CompletedTask;result=1;break;default:break;}return result;} } ", null, "[1]", "1", null)) { DisplayName = "Issue 137: await-pattern-switch" },
    ];

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public async Task Convert_AuditedBug_PreservesBehaviorOrRejectsUnsupportedProtocol(AuditCase test)
    {
        if (test.Failure is not null)
        {
            Exception? failure = null;
            try { await Compile(test.Source); }
            catch (Exception exception) { failure = exception; }
            Assert.IsNotNull(failure, $"Issue {test.Issue}: unsafe output was accepted.");
            StringAssert.Contains(failure.Message, test.Failure, StringComparison.OrdinalIgnoreCase);
            var location = failure switch
            {
                OperationTransformationException operation => operation.SourceLocation,
                SyntaxNodeTransformationException syntax => syntax.SourceLocation,
                _ => null
            };
            Assert.IsNotNull(location, failure.ToString());
            Assert.IsTrue(location.IsInSource, failure.ToString());
            return;
        }

        var script = await Compile(test.Source);
        Assert.AreEqual(script, await Compile(test.Source), "Emission must be deterministic.");
        _ = new Parser().ParseModule(script);
        var root = Path.Combine(RepositoryTemp.Root, "syntax-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
            if (test.RuntimeModule is { } runtimeModule)
                CopyRuntimeModule(root, runtimeModule);
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import { Run } from './app.mjs';
                globalThis.__jazorTest('issue {{test.Issue}}', async () => {
                  let actual, error;
                  try { actual = await Run(...{{test.Arguments}}); }
                  catch (caught) { error = caught; }
                  const expectedError = {{System.Text.Json.JsonSerializer.Serialize(test.Error)}};
                  if (expectedError !== null) {
                    if (!error || !error.message.includes(expectedError)) throw new Error(`expected ${expectedError}, got ${error}`);
                  } else {
                    if (error) throw error;
                    if (actual !== {{test.Expected}}) throw new Error(`unexpected value: ${actual}`);
                  }
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void CopyRuntimeModule(string root, string module)
    {
        var relativePath = Path.Combine("clr", "System", module);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var source = Path.Combine(directory.FullName, "src", "ECMAScript", relativePath);
            if (!File.Exists(source))
                continue;

            var destination = Path.Combine(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination);
            return;
        }

        throw new FileNotFoundException($"The ECMAScript runtime module '{module}' was not found.");
    }

    private static async Task<string> Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, "syntax-audit.cs");
        var compilation = CSharpCompilation.Create("SyntaxAudit", [tree], TestMetadataReferences.Net11
            .Add(MetadataReference.CreateFromFile(typeof(ECMAScript.Number).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        var converter = new AstConverter(compilation.GetTypeByMetadataName("M")!, compilation.GetSemanticModel(tree));
        return (await converter.Convert())!.ToKnRECMAScript();
    }
}
