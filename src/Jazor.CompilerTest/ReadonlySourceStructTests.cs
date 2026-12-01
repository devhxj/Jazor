using Jazor.Compiler;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class ReadonlySourceStructTests
{
    [TestMethod]
    public async Task ConvertModule_ReadonlyRefStruct_PreservesDefaultsAndByValueBoundaries()
    {
        var converter = Compile("""
            public static class App
            {
                public readonly ref struct Measurement
                {
                    public readonly int Value;
                    public Measurement(int value) { Value = value; }
                    public int Get() => Value;
                }

                private static Measurement Reset(Measurement value)
                {
                    value = default;
                    return value;
                }

                public static int Run()
                {
                    Measurement original = new(7);
                    Measurement copy = original;
                    Measurement reset = Reset(copy);
                    return original.Get() * 100 + copy.Get() * 10 + reset.Get();
                }
            }
            """);

        await RunOnNode(converter, 770);
    }

    [TestMethod]
    public async Task ConvertModule_ReadonlyRefStructByRefField_ReportsDeclaration()
    {
        var converter = Compile("""
            public static class App
            {
                public readonly ref struct Measurement
                {
                    public readonly ref int Value;
                    public Measurement(ref int value) { Value = ref value; }
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        StringAssert.Contains(error.Message, "by-reference storage-location protocol", StringComparison.Ordinal);
        Assert.AreEqual("Measurement", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_ReadonlyStruct_PreservesDefaultsAndByValueCalls()
    {
        var converter = Compile("""
            public static class App
            {
                private static Value zero;
                private static int calls;

                public readonly struct Value
                {
                    private readonly int number;
                    public bool IsSet { get; }
                    public Value()
                    {
                        calls++;
                        number = 7;
                        IsSet = true;
                    }

                    public int Read() => number;
                }

                private static Value ResetCopy(Value copied)
                {
                    copied = default;
                    return copied;
                }

                public static int Run()
                {
                    Value original = new();
                    Value copy = original;
                    Value reset = ResetCopy(copy);
                    Value[] values = new Value[2];
                    values[0] = copy;
                    copy = default;
                    return calls * 1000 + original.Read() * 100 + values[0].Read() * 10
                        + values[1].Read() + zero.Read() + reset.Read() + copy.Read()
                        + (original.IsSet && !values[1].IsSet && !zero.IsSet ? 1 : 0);
                }
            }
            """);

        await RunOnNode(converter, 1771);
    }

    [TestMethod]
    [DataRow("readonly")]
    [DataRow("")]
    public async Task ConvertModule_ImmutableStruct_DeconstructsNestedTargetsInOrder(string modifier)
    {
        var converter = Compile($$"""
            public static class App
            {
                internal static int trace;

                private static int Mark(int digit)
                {
                    trace = trace * 10 + digit;
                    return 0;
                }

                public static int Run()
                {
                    Pair original = new Pair(4, 5);
                    Pair copy = original;
                    var target = new Target();
                    Target Get(int digit) { Mark(digit); return target; }
                    ((Get(1).Number, Get(2).Number), int unused) = (copy, 0);
                    foreach (var (first, second) in new Pair[] { original })
                        return trace * 100 + first * 10 + second + target.Number;
                    return -1;
                }

                private sealed class Target
                {
                    public int Number;
                }
            }

            public {{modifier}} struct Pair
            {
                public readonly int Left;
                public readonly int Right;
                public Pair(int left, int right) { Left = left; Right = right; }
                public void Deconstruct(out int left, out int right)
                {
                    App.trace = App.trace * 10 + 3;
                    left = Left;
                    right = Right;
                }
            }
            """);

        await RunOnNode(converter, 123350);
    }

    [TestMethod]
    public async Task ConvertModule_MutableScalarStruct_ConstructsAndReadsArraySlots()
    {
        var converter = Compile("""
            public static class App
            {
                public struct Counter
                {
                    public int Value;
                    public Counter(int value) => Value = value;
                }

                private static Counter Identity(Counter value) => value;

                public static int Run()
                {
                    Counter original = new Counter(2);
                    var array = new Counter[2];
                    array[0] = Identity(original);
                    original = new Counter(3);
                    return original.Value * 100 + array[0].Value * 10 + array[1].Value;
                }
            }
            """);

        await RunOnNode(converter, 320);
    }

    [TestMethod]
    public async Task ConvertModule_MutableScalarRefStruct_DefaultZeroInitializes()
    {
        var converter = Compile("""
            public static class App
            {
                public ref struct Counter { public int Value; }

                public static int Run()
                {
                    Counter value = default;
                    return value.Value;
                }
            }
            """);

        await RunOnNode(converter, 0);
    }

    [TestMethod]
    [DataRow("value.Number = 1;", "value.Number")]
    [DataRow("value.Number++;", "value.Number")]
    [DataRow("System.Action change = () => value.Number = 1; change();", "value.Number")]
    [DataRow("Value[] values = [value]; values[0].Number = 1;", "values[0].Number")]
    [DataRow("(value.Number, _) = (1, 2);", "value.Number")]
    [DataRow("Change(ref value.Number);", "value.Number")]
    [DataRow("value = new Value { Number = 1 };", "Number")]
    public async Task ConvertModule_MutableScalarStruct_RejectsFieldWritesAfterConstruction(string statement, string expectedSpan)
    {
        var converter = Compile($$"""
            public static class App
            {
                public struct Value { public int Number; }
                private static void Change(ref int number) => number = 1;
                public static int Run()
                {
                    Value value = default;
                    {{statement}}
                    return value.Number;
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        StringAssert.Contains(error.Message, "requires value copies and a storage-location protocol", StringComparison.Ordinal);
        Assert.AreEqual(expectedSpan, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_MutableScalarStruct_RejectsRefLocalAlias()
    {
        var converter = Compile("""
            public static class App
            {
                public struct Value { public int Number; }

                public static int Run()
                {
                    Value value = default;
                    Value copy = value;
                    ref int alias = ref value.Number;
                    alias = 1;
                    return copy.Number;
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        StringAssert.Contains(error.Message, "Reference aliases", StringComparison.Ordinal);
        Assert.AreEqual("alias = ref value.Number",
            error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_MutableScalarStruct_RejectsConstructorReceiverEscape()
    {
        var converter = Compile("""
            public static class App
            {
                public struct Value
                {
                    public int Number;
                    public Value(int number)
                    {
                        Save(this);
                        Number = number;
                    }
                }

                private static Value saved;
                private static void Save(Value value) => saved = value;
                public static int Run() => new Value(1).Number + saved.Number;
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        StringAssert.Contains(error.Message, "cannot expose its receiver", StringComparison.Ordinal);
        Assert.AreEqual("this", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("struct Value { private int Number; }", "requires value copies and zero initialization")]
    [DataRow("struct Value { public int Number; public void Deconstruct(out int value) => value = Number++; }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public readonly int[] Numbers; }", "requires value copies and zero initialization")]
    [DataRow("struct Value { public Nested Item; public struct Nested { public int Number; } }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public readonly int Number; public Value(ref int number) => Number = number; }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public readonly int Number; public Value(params int[] numbers) => Number = numbers.Length; }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public readonly int Number; public Value(int number) : this() => Number = number; }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public readonly int Number = 2; public Value() {} }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public int Number { get; } = 2; public Value() {} }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public int this[int index] => index; }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public int Number { get; init; } }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public static event System.Action Changed { add {} remove {} } }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public static ref readonly int Read(in int number) => ref number; }", "requires value copies and zero initialization")]
    [DataRow("readonly struct Value { public static ref int Read(ref int number) => ref number; }", "requires value copies and zero initialization")]
    public async Task ConvertModule_UnsupportedStruct_ReportsDeclaration(string declaration, string message)
    {
        var converter = Compile("public static class App { private " + declaration + " }");

        var error = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        StringAssert.Contains(error.Message, message, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("public static object Run() => new Value();", "requires an independent CLR object identity")]
    [DataRow("private static object Box(Value? value) => value; public static object Run() => Box(new Value());", "requires an independent CLR object identity")]
    [DataRow("private static object Box(Value? value) { return value; } public static object Run() => Box(new Value());", "requires an independent CLR object identity")]
    [DataRow("public static object Run() { return new Value(); }", "requires an independent CLR object identity")]
    [DataRow("public static int Run() { var value = new Value() with { }; return value.Number; }", "requires a carrier-preserving copy")]
    [DataRow("public static System.Type Run() => typeof(Value);", "does not expose a stable runtime type token")]
    public async Task ConvertModule_ReadonlyStructUnsupportedRuntimeUse_ReportsBoundary(string member, string message)
    {
        var converter = Compile($$"""
            public static class App
            {
                private readonly struct Value { public readonly int Number; }
                {{member}}
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        StringAssert.Contains(error.Message, message, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("Box(value)", DisplayName = "Direct generic boxing")]
    [DataRow("Box<Value>", DisplayName = "Closed boxing method group")]
    [DataRow("Forward(value)", DisplayName = "Forwarded generic boxing")]
    public async Task ConvertModule_GenericStructBoxing_ReportsClosedCall(string call)
    {
        var converter = Compile($$"""
            public static class App
            {
                private readonly struct Value
                {
                    public readonly int Number;
                    public Value(int number) => Number = number;
                }

                private static object Box<T>(T value) => value;
                private static object Forward<T>(T value) => Box(value);

                public static object Run()
                {
                    var value = new Value(1);
                    {{(call == "Box<Value>" ? "System.Func<Value, object> box = Box<Value>; return box(value);" : $"return {call};")}}
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        StringAssert.Contains(error.Message, "requires an independent CLR object identity", StringComparison.Ordinal);
        Assert.AreEqual(call, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("ref T value", "ref value", "value", DisplayName = "Ref helper boxes T")]
    [DataRow("params T[] values", "value", "values[0]", DisplayName = "Params helper boxes T")]
    public async Task ConvertModule_GenericStructBoxing_FollowsIneligibleHelpers(
        string parameters, string argument, string boxed)
    {
        var converter = Compile($$"""
            public static class App
            {
                private readonly struct Value { public readonly int Number; }

                private static object Box<T>({{parameters}}) => {{boxed}};
                private static object Forward<T>(T value) => Box({{argument}});
                public static object Run() => Forward(new Value());
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        Assert.Contains("requires an independent CLR object identity", error.Message);
        var location = error.SourceLocation;
        Assert.AreEqual("Forward(new Value())", location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow("public static object Box<T>(T value) => value;", DisplayName = "Public generic method")]
    [DataRow("private static System.Func<object> Box<T>(T value) => () => value;", DisplayName = "Returned expression lambda")]
    [DataRow("private static System.Func<object> Box<T>(T value) { return () => { return value; }; }", DisplayName = "Returned block lambda")]
    [DataRow("private static System.Func<object> Box<T>(T value) { System.Func<object> boxed = () => value; return boxed; }", DisplayName = "Returned local captures outer value")]
    [DataRow("private static System.Func<T, object> Box<T>(T value) { System.Func<T, object> boxed = item => item; return boxed; }", DisplayName = "Returned local boxes its parameter")]
    public async Task ConvertModule_GenericStructBoxing_ReportsPublicAndReturnedClosure(string helper)
    {
        var converter = Compile($$"""
            public static class App
            {
                private readonly struct Value { public readonly int Number; }
                {{helper}}
                public static object Run()
                {
                    var value = new Value();
                    return Box(value);
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        StringAssert.Contains(error.Message, "requires an independent CLR object identity", StringComparison.Ordinal);
        Assert.AreEqual("Box(value)", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("var alias = factory; return alias;")]
    [DataRow("var alias = factory; var copy = alias; return copy;")]
    [DataRow("const int unrelated = 1; var alias = factory; return alias;")]
    [DataRow("factory = () => value; return factory;")]
    [DataRow("var alias = factory; const int unrelated = 1; return alias;")]
    [DataRow("var first = factory; System.Func<object> second = () => new object(); first = second; return chooseBox ? factory : first;")]
    [DataRow("return chooseBox ? () => value : () => new object();")]
    [DataRow("System.Func<object> result = () => new object(); if (chooseBox) result = factory; return result;")]
    public async Task ConvertModule_GenericStructBoxing_ReportsReturnedDelegateThroughLocalBindings(string statements)
    {
        var converter = Compile($$"""
            public static class App
            {
                private readonly struct Value { public readonly int Number; }

                private static System.Func<object> Make<T>(T value, bool chooseBox = true)
                {
                    System.Func<object> factory = () => value;
                    {{statements}}
                }

                public static bool Run()
                {
                    var box = Make(new Value());
                    return object.ReferenceEquals(box(), box());
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        StringAssert.Contains(error.Message, "requires an independent CLR object identity", StringComparison.Ordinal);
        Assert.AreEqual("Make(new Value())", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConvertModule_GenericStructBoxing_PreservesUnusedClosures()
    {
        var converter = Compile("""
            public static class App
            {
                private readonly struct Value
                {
                    public readonly int Number;
                    public Value(int number) => Number = number;
                }

                private static T Keep<T>(T value)
                {
                    System.Func<object> unused = () => value;
                    object Other<TInner>(TInner inner) => inner;
                    return value;
                }

                public static int Run() => Keep(new Value(42)).Number;
            }
            """);

        await RunOnNode(converter, 42);
    }

    [TestMethod]
    public async Task ConvertModule_GenericStructBoxing_PreservesUnusedDelegateAssignedInBranch()
    {
        var converter = Compile("""
            public static class App
            {
                private readonly struct Value { public readonly int Number; }
                private static System.Func<object> Make<T>(T value, bool condition)
                {
                    System.Func<object> unused = () => new object();
                    System.Func<object> result = () => new object();
                    if (condition)
                    {
                        unused = () => value;
                        var prior = result;
                        result = prior;
                    }
                    return result;
                }
                public static int Run()
                {
                    var factory = Make(new Value(), true);
                    return object.ReferenceEquals(factory(), factory()) ? 0 : 1;
                }
            }
            """);

        await RunOnNode(converter, 1);
    }

    [TestMethod]
    [DataRow("return alias;")]
    [DataRow("return true ? alias : () => value;")]
    [DataRow("{ return alias; }")]
    public async Task ConvertModule_GenericStructBoxing_PreservesReassignedReturnedDelegate(string returnStatement)
    {
        var converter = Compile($$"""
            public static class App
            {
                private readonly struct Value { public readonly int Number; }
                private static System.Func<object> Make<T>(T value)
                {
                    System.Func<object> result = () => value;
                    result = false ? () => value : () => new object();
                    var alias = result;
                    {{returnStatement}}
                }

                public static int Run()
                {
                    var factory = Make(new Value());
                    return object.ReferenceEquals(factory(), factory()) ? 0 : 1;
                }
            }
            """);

        await RunOnNode(converter, 1);
    }

    [TestMethod]
    public async Task ConvertModule_GenericReferenceBoxing_PreservesForwardingAndMethodGroups()
    {
        var converter = Compile("""
            public static class App
            {
                private static object Box<T>(T value) => value;
                private static object Forward<T>(T value) => Box(value);

                public static int Run()
                {
                    var value = new object();
                    System.Func<object, object> box = Box<object>;
                    return object.ReferenceEquals(value, Forward(value)) &&
                        object.ReferenceEquals(value, box(value)) ? 1 : 0;
                }
            }
            """);

        await RunOnNode(converter, 1);
    }

    [TestMethod]
    public async Task ConvertModule_WholeStructReceiverReplacement_ReportsStorageBoundary()
    {
        var converter = Compile("""
            public static class App
            {
                private struct Value
                {
                    private readonly int number;
                    public Value(int number) => this.number = number;
                    public void Reset() => this = default;
                    public int Number => number;
                }

                public static int Run()
                {
                    Value value = new(7);
                    value.Reset();
                    return value.Number;
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        StringAssert.Contains(error.Message, "requires replacing the original storage location", StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task ConvertModule_ReadonlyStruct_PreservesIndependentStorageAcrossAssignmentsAndDefaults()
    {
        var converter = Compile("""
            public static class App
            {
                private readonly struct Value
                {
                    public const int Seed = 5;
                    public readonly int Number;
                    public int Twice => Number + Number;
                    public Value(int number) { Number = number; }
                }

                private static Value Replace(Value value)
                {
                    int number = value.Number;
                    value = new Value(number + Value.Seed);
                    return value;
                }

                public static int Run()
                {
                    Value original = new(3);
                    Value[] snapshot = [original, default];
                    Value copy = Replace(original);
                    original = default;
                    return snapshot[0].Twice * 100 + copy.Number * 10 + original.Number + snapshot[1].Number;
                }
            }
            """);

        await RunOnNode(converter, 680);
    }

    private static AstConverter Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, "ReadonlySourceStruct.cs");
        var compilation = CSharpCompilation.Create("ReadonlySourceStruct", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.AsEnumerable()));
        return new AstConverter(compilation.GetTypeByMetadataName("App")!, compilation.GetSemanticModel(tree));
    }

    private static async Task RunOnNode(AstConverter converter, int expected)
    {
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var root = Directory.CreateDirectory(Path.Combine(RepositoryTemp.Root, "readonly-struct-" + Guid.NewGuid().ToString("N")));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "app.mjs"), module.ToKnRECMAScript());
            var testPath = Path.Combine(root.FullName, "test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import { Run } from "./app.mjs";
                globalThis.__jazorTest("readonly source struct semantics", () => {
                  const actual = Run();
                  if (actual !== {{expected}})
                    throw new Error(`expected {{expected}}, received ${actual}`);
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root.FullName, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
