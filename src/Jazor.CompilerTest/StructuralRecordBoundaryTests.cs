using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class StructuralRecordBoundaryTests
{
    [TestMethod]
    public async Task Convert_RecordEquality_ScalarPositionalValuesPreserveCSharpSemantics()
    {
        var converter = CreateConverter("""
            public record Open(int Value);
            public sealed record Scalar(string? Text, double Value);
            public sealed record Envelope(Scalar? Item, Scalar? Other);
            private static int trace;
            private static Scalar? Read(int digit, Scalar? value)
            {
                trace = trace * 10 + digit;
                return value;
            }

            public static bool Run()
            {
                trace = 0;
                var left = new Scalar(null, double.NaN);
                string? nothing = null;
                var right = new Scalar(nothing, double.NaN);
                if (Read(1, left) != Read(2, right) || !left.Equals(right) || left.Equals(null)
                    || new Open(1) != new Open(1) || new Open(1) == new Open(2)
                    || new Scalar("same", -0.0) != new Scalar("same", 0.0)
                    || (Scalar?)null != null || left == null || trace != 12 ||
                    new Envelope(left, null) != new Envelope(right, null) ||
                    !new Envelope(left, right).Equals(new Envelope(right, left)) ||
                    new Envelope(null, left) == new Envelope(right, left))
                    return false;

                try
                {
                    Read(3, null)!.Equals(Read(4, right));
                    return false;
                }
                catch
                {
                    return trace == 1234;
                }
            }
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var root = RepositoryTemp.CreateDirectory("jazor-record-equality-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "artifact.mjs"), module.ToKnRECMAScript());
            var path = Path.Combine(root, "run.mjs");
            await File.WriteAllTextAsync(path, """
                import { Run } from './artifact.mjs';
                globalThis.__jazorTest('scalar record equality', () => {
                    if (Run() !== true) throw Error('record comparison diverged');
                });
                """);
            await Jazor.NodeHost.NodeModuleRunner.RunAsync(root, path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task Convert_RecordEquality_RecursivelyComparesEnumValuesAcrossSharedMemberTypes()
    {
        var converter = CreateConverter("""
            public enum Mode { Quiet = 1, Loud = 2 }
            public sealed record Channel(Mode Mode);
            public sealed record Pair(Channel Left, Channel Right);

            public static bool Run()
            {
                var original = new Pair(new Channel(Mode.Quiet), new Channel(Mode.Loud));
                var equal = new Pair(new Channel(Mode.Quiet), new Channel(Mode.Loud));
                var different = new Pair(new Channel(Mode.Quiet), new Channel(Mode.Quiet));
                return original == equal && original.Equals(equal) && original != different;
            }
            """);

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        await RunScriptAsync(module.ToKnRECMAScript(), """
            import { Run } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('nested enum equality', () => assert.equal(Run(), true));
            """);
    }

    [TestMethod]
    public async Task Convert_RecordEquality_ObservesExportedProjectionOrder()
    {
        var converter = CreateConverter("""
            public sealed record Scalar(double Value, string? Label);
            public sealed record Box(Scalar Item, int Tail);
            public static bool Equal(Scalar left, Scalar right) => left == right;
            public static bool Different(Scalar left, Scalar right) => left != right;
            public static bool Typed(Scalar left, Scalar right) => left.Equals(right);
            public static bool Nested(Box left, Box right) => left == right;
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        await RunScriptAsync(module.ToKnRECMAScript(), """
            import { Different, Equal, Nested, Typed } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('record projection order', () => {
                const trace = [];
                const row = (id, value) => ({
                    get Value() { trace.push(id + '.Value'); return value; },
                    get Label() { trace.push(id + '.Label'); return 'same'; }
                });
                const a = row('a', NaN), b = row('b', NaN), c = row('c', 1);
                const check = (result, expected, reads) => {
                    assert.equal(result, expected);
                    assert.deepEqual(trace.splice(0), reads);
                };
                check(Equal(a, a), true, []);
                check(Different(a, a), false, []);
                check(Typed(a, a), true, []);
                check(Equal(a, b), true, ['a.Value', 'b.Value', 'a.Label', 'b.Label']);
                check(Different(a, c), true, ['a.Value', 'c.Value']);
                check(Typed(c, a), false, ['c.Value', 'a.Value']);
                const box = id => ({
                    get Item() { trace.push(id + '.Item'); return a; },
                    get Tail() { trace.push(id + '.Tail'); return 1; }
                });
                check(Nested(box('left'), box('right')), true, [
                    'left.Item', 'right.Item', 'left.Tail', 'right.Tail'
                ]);
            });
            """);
    }

    [TestMethod]
    [DataRow("public record Unsupported(int Value);", "left == right")]
    [DataRow("public sealed record Unsupported(int Value = 0);", "left == right")]
    [DataRow("public sealed record Unsupported(int Value) { private int extra; }", "left == right")]
    [DataRow("public sealed record Unsupported(int Value) { public bool Equals(Unsupported? other) => false; }", "left == right")]
    [DataRow("public sealed record Unsupported(string toString);", "left == right")]
    [DataRow("public sealed record Unsupported(Unsupported? Next, int Value);", "left == right")]
    [DataRow("public sealed record Custom(int Value) { public bool Equals(Custom? other) => false; } public sealed record Unsupported(Custom Item);", "left == right")]
    public async Task Convert_RecordEquality_RejectsUnprovedValueSemantics(string declaration, string expression)
    {
        var converter = CreateConverter($$"""
            {{declaration}}
            public static bool Run(Unsupported left, Unsupported right) => {{expression}};
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        var location = failure.SourceLocation;
        Assert.AreEqual(expression, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_AuthoredRecordEquals_ExecutesBodyForDirectCallAndMethodGroup()
    {
        var converter = CreateConverter("""
            private static int trace;
            public sealed record Explicit(int Value)
            {
                public bool Equals(Explicit? other)
                {
                    trace = trace * 10 + Value;
                    return other is not null && Value < other.Value;
                }
            }
            public static bool Direct() => new Explicit(2).Equals(new Explicit(3));
            public static bool Bound()
            {
                System.Func<Explicit?, bool> equals = new Explicit(3).Equals;
                return equals(new Explicit(2));
            }
            public static int Trace() => trace;
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        await RunScriptAsync(module.ToKnRECMAScript(), """
            import { Direct, Bound, Trace } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('authored record equality', () => {
                assert.equal(Direct(), true);
                assert.equal(Trace(), 2);
                assert.equal(Bound(), false);
                assert.equal(Trace(), 23);
            });
            """);
    }

    [TestMethod]
    public async Task Convert_RecordConstants_UseBoundValuesWithoutRunningStaticInitialization()
    {
        var converter = CreateConverter("""
            private static int initializations;
            public sealed record Limits<T>(int Value)
            {
                public const int Step = 2 + 3;
                public const string? Missing = null;
                static Limits() => ++initializations;
            }
            public readonly record struct Wide { public const long Limit = 9007199254740993L; }
            public static Row First() => new Row(Limits<int>.Step);
            public static int Second() => Limits<string>.Step + initializations;
            public static string? Missing() => Limits<int>.Missing;
            public static long Maximum() => Wide.Limit;
            """);
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import { First, Second, Missing, Maximum } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('record constant consumers', () => {
                assert.deepEqual(First(), { Value: 5 });
                assert.equal(Second(), 5);
                assert.equal(Missing(), null);
                assert.equal(Maximum(), 9007199254740993n);
            });
            """);
    }

    [TestMethod]
    public async Task Convert_MetadataRecordConstant_EmbedsValueFromReferenceAssembly()
    {
        var library = CSharpCompilation.Create("RecordConstants",
            [CSharpSyntaxTree.ParseText("""
                public sealed record Settings { public const string Mode = "from metadata"; }
                """, TestMetadataReferences.PreviewParseOptions)], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = library.Emit(image, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false));
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var converter = CreateConverter("public static string Run() => Settings.Mode;",
            MetadataReference.CreateFromImage(image.ToArray()));
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import { Run } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('reference assembly constant', () => assert.equal(Run(), 'from metadata'));
            """);
    }

    [TestMethod]
    public async Task Convert_RecordStaticHelpers_ShareModuleStorageAndKeepObjectLiterals()
    {
        const string source = """
            private static int first = Rules.Advance(1);
            public sealed record Rules(int Value)
            {
                internal static int Count;
                public static int Advance(int n) => n == 0 ? Count : ++Count + Advance(n - 1);
                public static int Advance() => Advance(1);
            }
            public static Row First() => new Row(first + Rules.Advance(2));
            public static int Second() { System.Func<int> next = Rules.Advance; return next(); }
            public static Rules Data(int count) => new Rules(count);
            public static int Current() => Rules.Count;
            """;
        var script = (await CreateConverter(source).Convert())!.ToKnRECMAScript();
        var repeated = (await CreateConverter(source).Convert())!.ToKnRECMAScript();
        Assert.AreEqual(script, repeated);

        await RunScriptAsync(script, """
            import * as module from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('record static helpers', () => {
                assert.equal(module.Current(), 1);
                assert.deepEqual(module.First(), { Value: 10 });
                assert.equal(module.Second(), 8);
                assert.equal(module.Current(), 4);
                assert.deepEqual(module.Data(5), { Value: 5 });
                assert.deepEqual(Object.keys(module).sort(), ['Current', 'Data', 'First', 'Nominal', 'Second']);
            });
            """);
    }

    [TestMethod]
    [DataRow("int", "Rules.Count", "Rules.Count", DisplayName = "Mutable static storage")]
    [DataRow("int", "Rules.Count++", "Rules.Count", DisplayName = "Static update")]
    [DataRow("int", "Rules.Limit", "Rules.Limit", DisplayName = "Readonly initialized field")]
    [DataRow("int", "Rules.Version", "Rules.Version", DisplayName = "Static property")]
    [DataRow("int", "Rules.Read(3)", "Rules.Read(3)", DisplayName = "Recursive helper")]
    [DataRow("System.Func<int, int>", "Rules.Read", "Rules.Read", DisplayName = "Static method group")]
    public async Task Convert_RecordStaticRuntimeMember_ReportsAuthoredUse(string returnType, string expression, string expectedSource)
    {
        var converter = CreateConverter($$"""
            public sealed record Rules
            {
                public static int Count;
                public static readonly int Limit = 10;
                public static int Version => Count + 1;
                public static int Read(int n) => n == 0 ? Count : 1 + Read(n - 1);
            }
            public static {{returnType}} Run() => {{expression}};
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        Assert.Contains("record", failure.Message);
        Assert.Contains("module", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(expectedSource, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow("System.Func<Row, Row, bool>", "EqualityComparer<Row>.Default.Equals", "Equals", DisplayName = "Bound default equality")]
    [DataRow("System.Func<Row, int>", "comparer.GetHashCode", "GetHashCode", DisplayName = "Bound interface hash")]
    [DataRow("bool", "EqualityComparer<Cell?>.Default.Equals(left, right)", "Equals", DisplayName = "Nullable record struct operands")]
    [DataRow("bool", "EqualityComparer<Row>.Default.Equals(null, null)", "Equals", DisplayName = "Typed comparer with two nulls")]
    [DataRow("bool", "System.Nullable.Equals(left, right)", "Equals", DisplayName = "Nullable equality helper")]
    [DataRow("System.Func<Cell?, int>", "EqualityComparer<Cell?>.Default.GetHashCode", "GetHashCode", DisplayName = "Bound nullable record hash")]
    [DataRow("System.Func<object, bool>", "((object)row).Equals", "Equals", DisplayName = "Bound boxed receiver")]
    [DataRow("System.Func<Row, Row, bool>", "object.Equals", "Equals", DisplayName = "Object equality bound to record parameters")]
    [DataRow("bool", "((System.IEquatable<Row>)row).Equals(row)", "Equals", DisplayName = "Generated record equality through interface")]
    [DataRow("bool", "parent != derived", "operator !=", DisplayName = "Base and derived record equality")]
    public async Task Convert_RecordEquality_ReportsAuthoredUse(string resultType, string expression, string member)
    {
        var converter = CreateConverter($$"""
            public sealed record Nested(Row Item);
            public record Parent(int Id);
            public sealed record Derived(int Id) : Parent(Id);
            public static {{resultType}} Run(Row row, IEqualityComparer<Row> comparer, Cell? left, Cell? right,
                Parent parent, Derived derived) => {{expression}};
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        Assert.Contains(member, failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(expression, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ConditionalRecordHash_ReportsTheBoundCall()
    {
        var converter = CreateConverter("public static int? Run(Row? row) => ((object?)row)?.GetHashCode();");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        Assert.Contains("object.GetHashCode()", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(".GetHashCode()", location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_RecordSetWithCollidingHashes_ReportsSetOperation()
    {
        var converter = CreateConverter("""
            public sealed record Key(int Id) { public override int GetHashCode() => 0; }
            public static bool Add(HashSet<Key> set, Key key) => set.Add(key);
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        Assert.Contains("does not have JS-stable default equality", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("set.Add(key)", location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ExplicitRecordComparison_PreservesIdentityFieldsAndKeyCollisions()
    {
        var converter = CreateConverter("""
            public sealed class ByValue : IEqualityComparer<Row>
            {
                public bool Equals(Row? left, Row? right) =>
                    left is not null && right is not null && left.Value == right.Value;
                public int GetHashCode(Row row) => row.Value % 2;
            }
            public static Row Make(int value) => new Row(value);
            public static bool Check(Row? left, Row? right) => new ByValue().Equals(left, right);
            public static int Key(Row row) => new ByValue().GetHashCode(row);
            public static bool Same(Row? left, Row? right) => object.ReferenceEquals(left, right);
            public static System.Func<Row[], Row[], bool> ArrayEquality() => object.Equals;
            """);
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import { ArrayEquality, Check, Key, Make, Same } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('record identity and explicit keys', () => {
                const a = Make(1), b = Make(1), c = Make(3);
                assert.deepEqual(a, { Value: 1 });
                assert.equal(Same(a, a), true);
                assert.equal(Same(a, b), false);
                assert.equal(Check(a, b), true);
                assert.equal(Check(null, b), false);
                assert.equal(Key(a), Key(c));
                assert.equal(Check(a, c), false);
                const equal = ArrayEquality(), rows = [a];
                assert.equal(equal(rows, rows), true);
                assert.equal(equal(rows, [a]), false);
            });
            """);
    }

    [TestMethod]
    public async Task Convert_RecordInstanceHelpers_BindReceiverAndPreserveEvaluation()
    {
        var converter = CreateConverter("""
            private static int trace;
            public record Counter(int Value)
            {
                public int Twice => this.Value * 2;
                public int Computed { get { trace = trace * 10 + 4; return Twice + Value; } }
                public int Read(int add) { trace = trace * 10 + 3; return Computed + add; }
                public int NoReceiver() => 9;
            }
            private static Counter Make(int digit, int value)
            {
                trace = trace * 10 + digit;
                return new Counter(value);
            }
            private static int Argument() { trace = trace * 10 + 2; return 7; }
            public sealed record Derived(int Value) : Counter(Value);
            public static int Inherited() => new Derived(5).NoReceiver();
            public static Counter Data() => new Counter(11);
            public static int Direct() => Make(1, 5).Read(Argument());
            public static System.Func<int, int> Bind() => Make(5, 7).Read;
            public static int? Maybe(Counter? row) => row?.Computed;
            public static int? MaybeCall(Counter? row) => row?.Read(Argument());
            public static int NullCall(Counter row) => row.NoReceiver();
            public static System.Func<int> NullBind(Counter row) => row.NoReceiver;
            public static int Trace() => trace;
            """);
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import * as module from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('record instance helpers', () => {
                assert.equal(module.Direct(), 22);
                assert.equal(module.Trace(), 1234);
                const read = module.Bind();
                assert.equal(module.Trace(), 12345);
                assert.equal(module.Maybe(null), null);
                assert.equal(module.MaybeCall(null), null);
                assert.equal(module.Trace(), 12345);
                assert.equal(read(2), 23);
                assert.equal(module.Trace(), 1234534);
                assert.equal(module.Maybe({ Value: 5 }), 15);
                assert.equal(module.Trace(), 12345344);
                assert.throws(() => module.NullCall(null), TypeError);
                assert.throws(() => module.NullBind(null), TypeError);
                assert.deepEqual(module.Data(), { Value: 11 });
                assert.equal(module.Inherited(), 9);
            });
            """);
    }

    [TestMethod]
    [DataRow("return ((IReader)row).Read();", "((IReader)row).Read()", DisplayName = "Call through an interface cast")]
    [DataRow("System.Func<int> read = ((IReader)row).Read; return read();", "((IReader)row).Read", DisplayName = "Interface method group")]
    [DataRow("return ((IReader)row)?.Read() ?? 0;", ".Read()", DisplayName = "Conditional interface call")]
    [DataRow("source.Changed += row.Read; return 0;", "row.Read", DisplayName = "Method group used as an event handler")]
    public async Task Convert_StructuralRecordInstanceMethod_ReportsBoundUse(string body, string expectedSource)
    {
        var converter = CreateConverter($$"""
            private static int calls;
            public interface IReader { int Read(); }
            public sealed record Counter(int Value) : IReader
            {
                public int Read() => this.Value + ++calls;
            }
            public sealed class Source { public event System.Func<int>? Changed; }
            public static int Run(Counter row, Source source) { {{body}} }
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        Assert.Contains("Structural record instance method 'Fixture.Counter.Read()'", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(expectedSource, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow("() => ((IReader)row).Read()", "((IReader)row).Read()")]
    [DataRow("() => ((IReader)row)?.Read() ?? 0", ".Read()")]
    [DataRow("((IReader)row).Read", "((IReader)row).Read")]
    public async Task Convert_NullableBoxedRecordMethod_ReportsBoundUse(string expression, string expectedSource)
    {
        var converter = CreateConverter($$"""
            public interface IReader { int Read(); }
            public readonly record struct Reader(int Value) : IReader
            {
                public int Read() => Value;
            }
            public static System.Func<int> Run(Reader? row) => {{expression}};
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains("Structural record instance method 'Fixture.Reader.Read()'", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(expectedSource, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_BoxedRecordMethod_ReportsExplicitGenericImplementation()
    {
        var converter = CreateConverter("""
            public interface IReader { int Read<T>(T input); }
            public readonly record struct Reader(int Value) : IReader
            {
                int IReader.Read<T>(T input) => Value;
            }
            public static int Run(Reader row) => ((IReader)row).Read(2);
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());
        Assert.Contains("IReader.Read<T>", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("((IReader)row).Read(2)", location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_RecordHelperAndClassDispatch_PreserveBehaviorAndObjectLiteral()
    {
        var converter = CreateConverter("""
            public sealed record Counter(int Value) { public int Read() => Value + 10; }
            public interface IReader { int Read(); }
            public sealed class ClassReader : IReader { public int Read() => 7; }
            private static int creations;
            private static int reads;
            public static Counter Make() => new Counter(++creations);
            public static int ReadData(this Counter row) => row.Value + ++reads;
            public static int Run() => Make().ReadData() + ((IReader)new ClassReader()).Read();
            """);
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import { Make, Run } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('record helper and class dispatch', () => {
                assert.equal(Run(), 9);
                assert.deepEqual(Make(), { Value: 2 });
                assert.equal(Run(), 12);
            });
            """);
    }

    [TestMethod]
    public async Task Convert_CustomRecordAccessors_ReadAndWriteThroughSameProperty()
    {
        var converter = CreateConverter("""
            public record Counter
            {
                public int Stored { get; set; } = 4;
                public int Value
                {
                    get => Stored + 1;
                    set => Stored = value * 2;
                }
            }

            public static int Run()
            {
                var counter = new Counter();
                var initial = counter.Value;
                var assigned = counter.Value = 8;
                return initial * 1000 + assigned * 100 + counter.Value;
            }
            """);
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import { Run } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('custom record accessors on one property', () => {
                assert.equal(Run(), 5817);
            });
            """);
    }

    [TestMethod]
    public async Task Convert_CustomRecordSetter_UpdatesStructuralStateAndReturnsAssignedValue()
    {
        var converter = CreateConverter("""
            private static int trace;
            public record Counter
            {
                public int Stored { get; set; } = 0;
                public int Value
                {
                    set
                    {
                        Stored = value * 2;
                        trace = trace * 10 + 3;
                        value = 99;
                    }
                }
            }
            private static Counter Receiver(Counter row) { trace = trace * 10 + 1; return row; }
            private static int Assigned() { trace = trace * 10 + 2; return 5; }
            public static Counter Make() => new Counter();
            public static int Assign(Counter row) => Receiver(row).Value = Assigned();
            public static int Trace() => trace;
            """);
        var script = (await converter.Convert())!.ToKnRECMAScript();
        await RunScriptAsync(script, """
            import { Assign, Make, Trace } from './app.mjs';
            import assert from 'node:assert/strict';
            globalThis.__jazorTest('custom record setter', () => {
                const row = Make();
                assert.deepEqual(row, { Stored: 0 });
                assert.equal(Assign(row), 5);
                assert.deepEqual(row, { Stored: 10 });
                assert.equal(Trace(), 123);
                assert.throws(() => Assign(null), TypeError);
                assert.equal(Trace(), 12312);
            });
            """);
    }

    [TestMethod]
    [DataRow("row.Next", "Next", "row.Next", DisplayName = "Getter mutates synthesized backing field")]
    [DataRow("row.Size = 3", "Size", "row.Size", DisplayName = "Setter transforms stored value")]
    [DataRow("new Options { Text = null }", "Text", "Text = null", DisplayName = "Null initializer calls setter")]
    [DataRow("row with { Size = 3 }", "Size", "Size = 3", DisplayName = "With initializer calls setter")]
    [DataRow("row is { Next: 1 }", "Next", "Next", DisplayName = "Property pattern calls getter")]
    [DataRow("new Options { Child = { Value = 1 } }", "Child", "Child = { Value = 1 }", DisplayName = "Nested initializer calls getter")]
    public async Task Convert_CustomRecordAccessor_ReportsAuthoredUse(string expression, string member, string expectedSource)
    {
        var converter = CreateConverter($$"""
            public sealed record Options
            {
                public int Next { get => ++field; }
                public int Size { get; set => field = value * 2; }
                private string? text;
                public string? Text { get => text; set => text = value ?? "default"; }
                public ChildData Child => new ChildData();
            }
            public sealed record ChildData { public int Value { get; set; } }
            public static object Run(Options row) => {{expression}};
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains($"Structural record property 'Fixture.Options.{member}'", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("structural-record.cs", location.SourceTree!.FilePath);
        Assert.AreEqual(expectedSource, location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow("return new Sample(1, 2);", "new Sample(1, 2)", DisplayName = "Construction with computed positional property")]
    [DataRow("return row is Sample(_, 2);", "Sample(_, 2)", DisplayName = "Discarded positional pattern still calls getter")]
    [DataRow("var (_, y) = row; return y;", "var (_, y)", DisplayName = "Discarded deconstruction output still calls getter")]
    [DataRow("foreach (var (_, y) in rows) return y; return 0;", "(_, y)", DisplayName = "Foreach deconstructs each record")]
    public async Task Convert_CustomPositionalRecordAccessor_ReportsAuthoredUse(string body, string expectedSource)
    {
        var converter = CreateConverter($$"""
            public sealed record Sample(int X, int Y)
            {
                public int X => ++reads + Y;
                private int reads;
            }
            public static object Run(Sample row, Sample[] rows) { {{body}} }
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains("Sample.X", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual(expectedSource, location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_RecordCollectionInitializer_ReportsTheBoundAddWithoutAKey()
    {
        var converter = CreateConverter("""
            public sealed record Entries : System.Collections.IEnumerable
            {
                public void Add(int value) { }
                public System.Collections.IEnumerator GetEnumerator() => null!;
            }
            public static Entries Run() => new Entries { 42 };
            """);

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());

        Assert.Contains("Entries.Add(int)", failure.Message);
        Assert.Contains("Add(key, value)", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("42", location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_CustomRecordPropertyInitializer_ReportsConstructionThatWouldLoseSideEffect()
    {
        var converter = CreateConverter("""
            private static int count;
            public sealed record Counted
            {
                public int Value { get => field * 2; } = ++count;
            }
            public static Counted Run() => new Counted();
            """);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains("Counted.Value", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("new Counted()", location.SourceTree!.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "Implementation assembly")]
    [DataRow(true, DisplayName = "Public reference assembly")]
    public async Task Convert_MetadataRecordAccessors_DistinguishesCustomBodiesFromAutoProperties(bool referenceAssembly)
    {
        var library = CSharpCompilation.Create("OptionsLibrary",
            [CSharpSyntaxTree.ParseText("""
                public sealed record Options(int Id)
                {
                    public int Size { get; set => field = value * 2; }
                    public int Count { get; init; }
                }
                """, TestMetadataReferences.PreviewParseOptions)], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = library.Emit(image, options: new EmitOptions(metadataOnly: referenceAssembly, includePrivateMembers: !referenceAssembly));
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var reference = MetadataReference.CreateFromImage(image.ToArray());

        var converter = CreateConverter("public static void Run(Options row) { row.Size = 3; }", reference);
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains("Options.Size", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("row.Size", location.SourceTree!.GetText().ToString(location.SourceSpan));

        var control = CreateConverter("public static Options Run() => new Options(7) { Count = 3 };", reference);
        var script = (await control.Convert())!.ToKnRECMAScript();
        Assert.Contains("Id: 7", script);
        Assert.Contains("Count: 3", script);
    }

    [TestMethod]
    [DataRow("object? value", "value is Row", "value is Row", false, DisplayName = "Bare type test on nullable input")]
    [DataRow("object? value", "value is Row row", "Row row", false, DisplayName = "Declaration pattern on nullable input")]
    [DataRow("object? value", "value as Row", "value as Row", true, DisplayName = "As cast on nullable input")]
    [DataRow("", "(object?)null as Row", "(object?)null as Row", true, DisplayName = "Explicit null input")]
    [DataRow("", "(object)new OtherRow(1) as Row", "(object)new OtherRow(1) as Row", true, DisplayName = "As cast of same-shaped record")]
    [DataRow("", "(object)new OtherRow(1) is Row { Value: 1 }", "Row { Value: 1 }", false, DisplayName = "Property pattern on same-shaped record")]
    [DataRow("", "(object)new OtherRow(1) is Row(1)", "Row(1)", false, DisplayName = "Positional pattern on same-shaped record")]
    public async Task Convert_NominalRecordChecksReportAuthoredExpression(
        string parameters, string expression, string expectedSource, bool isCast)
    {
        var converter = CreateConverter($"public static object? Run({parameters}) => {expression};");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(async () => await converter.Convert());
        Assert.Contains("Structural type 'Fixture.Row' uses structural lowering and does not support nominal runtime type checks.", failure.Message);
        Assert.Contains(isCast ? "Use a typed assignment" : "Use a property or positional pattern on a statically typed record", failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("structural-record.cs", location.SourceTree!.FilePath);
        Assert.AreEqual(expectedSource, location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_TypedRecordAlternativesAndNominalClassPreserveBehavior()
    {
        var converter = CreateConverter("""
            private static int reads;
            private static Row? Read(Row? row) { reads++; return row; }
            private static bool CheckProperties(Row? row) => Read(row) is { Value: 1 };
            private static bool CheckPosition(Row? row) => Read(row) is Row(1);
            private static Row? CastKnown(Row? row) => Read(row) as Row;
            private static bool CheckNullableStruct(Cell? cell) => cell is Cell { };
            private static bool CheckNullableStructPosition(Cell? cell) => cell is Cell(1);
            private static bool CheckClass(object? value) => value is Nominal;
            private static Nominal? CastClass(object? value) => value as Nominal;
            public static bool Run()
            {
                var row = new Row(1);
                var other = new OtherRow(1);
                var nominal = new Nominal(1);
                Row assigned = row;
                return CheckProperties(assigned) && CheckPosition(assigned) &&
                    !CheckProperties(null) && !CheckPosition(null) &&
                    CastKnown(assigned) is { Value: 1 } && CastKnown(null) is null &&
                    !CheckNullableStruct(null) && CheckNullableStruct(new Cell(1)) &&
                    !CheckNullableStructPosition(null) && CheckNullableStructPosition(new Cell(1)) &&
                    CheckClass(nominal) && !CheckClass(other) && !CheckClass(null) &&
                    CastClass(nominal) == nominal && CastClass(other) is null &&
                    CastClass(null) is null && reads == 6;
            }
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.Contains("instanceof Nominal", script);
        Assert.DoesNotContain("instanceof Row", script);

        await RunScriptAsync(script, """
            import { Run } from './app.mjs';
            globalThis.__jazorTest('typed records and nominal classes', () => {
                if (Run() !== true) throw new Error('Incorrect pattern, cast, or evaluation count');
            });
            """);
    }

    private static async Task RunScriptAsync(string script, string test)
    {
        var root = Path.Combine(RepositoryTemp.Root, "structural-record-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, test);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AstConverter CreateConverter(string declaration, params MetadataReference[] references)
    {
        var tree = CSharpSyntaxTree.ParseText($$"""
            using System.Collections.Generic;
            public static class Fixture
            {
                public sealed record Row(int Value);
                public sealed record OtherRow(int Value);
                public readonly record struct Cell(int Value);
                public sealed class Nominal
                {
                    public Nominal(int value) { Value = value; }
                    public int Value { get; }
                }
                {{declaration}}
            }
            """, TestMetadataReferences.PreviewParseOptions, "structural-record.cs");
        var compilation = CSharpCompilation.Create("StructuralRecord", [tree], TestMetadataReferences.Net11.AddRange(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));
    }
}
