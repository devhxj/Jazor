using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

[TestClass]
public sealed partial class ReleaseControlFlowCoverageTests
{
    [TestMethod]
    public async Task AsyncForEach_AwaitsPatternDisposalOnBreak()
    {
        await AssertJavaScriptAsync("""
            public sealed class Cursor
            {
                private bool started;
                public Cursor GetAsyncEnumerator() { trace += "G"; return this; }
                public int Current { get { trace += "C"; return 9; } }
                public System.Threading.Tasks.Task<bool> MoveNextAsync()
                {
                    trace += "M";
                    var next = !started;
                    started = true;
                    return System.Threading.Tasks.Task.FromResult(next);
                }
                public async System.Threading.Tasks.Task DisposeAsync()
                {
                    trace += "D";
                    await System.Threading.Tasks.Task.CompletedTask;
                    trace += "F";
                }
            }

            private static string trace = "";
            public static async System.Threading.Tasks.Task<string> Run(bool stop)
            {
                trace = "";
                await foreach (var value in new Cursor())
                {
                    trace += value;
                    if (stop) break;
                }
                return trace;
            }
            """, """
            assert.equal(await Run(true), "GMC9DF");
            assert.equal(await Run(false), "GMC9MDF");
            """);
    }

    [TestMethod]
    [DataRow("MoveNextAsync", "public Awaitable<bool> MoveNextAsync() => new Awaitable<bool>();", "public System.Threading.Tasks.Task DisposeAsync() => System.Threading.Tasks.Task.CompletedTask;")]
    [DataRow("DisposeAsync", "public System.Threading.Tasks.Task<bool> MoveNextAsync() => System.Threading.Tasks.Task.FromResult(false);", "public Awaitable<int> DisposeAsync() => new Awaitable<int>();")]
    public async Task AsyncForEach_CustomAwaitablesFailAtTheLoop(string method, string moveNext, string dispose)
    {
        var converter = CreateConverter($$"""
            public sealed class Cursor
            {
                public Cursor GetAsyncEnumerator() => this;
                public int Current => 1;
                {{moveNext}}
                {{dispose}}
            }
            public sealed class Awaitable<T>
            {
                public System.Runtime.CompilerServices.TaskAwaiter<T> GetAwaiter() => throw new System.Exception();
            }
            public static async System.Threading.Tasks.Task Run()
            {
                await foreach (var value in new Cursor()) { }
            }
            """, out var model);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains(method, error.Message);
        Assert.Contains("await foreach", model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public void HostForEachHelpers_SourceEnumerationAndCustomDeconstructionRequireFullLowering()
    {
        CreateConverter("""
            public sealed class Collection
            {
                public Cursor GetEnumerator() => new Cursor();
            }
            public sealed class Cursor
            {
                public Element Current => new Element();
                public bool MoveNext() => false;
            }
            public sealed class Element
            {
                public void Deconstruct(out int first, out int second) { first = 1; second = 2; }
            }
            public static void Run(Collection values, Element[] elements)
            {
                foreach (var value in values) { }
                foreach (var (first, second) in elements) { }
            }
            """, out var model);

        var loops = model.SyntaxTree.GetRoot().DescendantNodes().OfType<CommonForEachStatementSyntax>()
            .Select(syntax => (IForEachLoopOperation)model.GetOperation(syntax)!).ToArray();
        var walker = new SemanticWalker(true);
        var collectionFailure = Assert.ThrowsExactly<OperationTransformationException>(
            () => walker.BuildForEachLoopCollection(loops[0], new SenseArgument()));
        Assert.Contains("not automatically a JavaScript iterable", collectionFailure.Message);
        var bindingFailure = Assert.ThrowsExactly<OperationTransformationException>(
            () => walker.BuildForEachLoopBinding(loops[1], new SenseArgument()));
        Assert.Contains("per-iteration statements", bindingFailure.Message);
        Assert.Contains("(first, second)", model.SyntaxTree.GetText().ToString(bindingFailure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public void HostForEachHelpers_StringCollectionProjectsUtf16CodeUnits()
    {
        CreateConverter("""
            public static void Run(string text)
            {
                foreach (char unit in text) { }
            }
            """, out var model);
        var syntax = model.SyntaxTree.GetRoot().DescendantNodes().OfType<ForEachStatementSyntax>().Single();
        var loop = Assert.IsInstanceOfType<IForEachLoopOperation>(model.GetOperation(syntax));
        var walker = new SemanticWalker(true);

        var collection = walker.BuildForEachLoopCollection(loop, new SenseArgument());
        var binding = walker.BuildForEachLoopBinding(loop, new SenseArgument());

        Assert.AreEqual("text.split(\"\")", collection.ToKnRECMAScript());
        Assert.Contains("unit", binding.ToKnRECMAScript());
    }

    [TestMethod]
    public async Task ListPattern_RangeIndexerReceivesStartAndEndFlags()
    {
        await AssertJavaScriptAsync("""
            public sealed class Carrier
            {
                public int Length => 4;
                public int this[System.Index index] => index.IsFromEnd ? index.Value + 10 : index.Value;
                public int this[System.Range range] => range.Start.Value * 10 + range.End.Value
                    + (range.Start.IsFromEnd ? 100 : 0) + (range.End.IsFromEnd ? 1000 : 0);
            }
            public static int Run(int expected)
            {
                Carrier value = new Carrier();
                return value is [0, .. var slice, 11] && slice == expected ? slice : -1;
            }
            """, """
            assert.equal(Run(1011), 1011);
            assert.equal(Run(11), -1);
            """, requiresClrCatalog: true);
    }

    [TestMethod]
    public async Task ListPattern_UsesCountAndSliceMethodsWithoutReevaluatingLength()
    {
        await AssertJavaScriptAsync("""
            private static int reads;
            public sealed class Carrier
            {
                public int Count { get { reads++; return 5; } }
                public int this[int index] => index;
                public int Slice(int start, int length) => start * 10 + length;
            }
            public static int Run(bool exists)
            {
                reads = 0;
                Carrier value = exists ? new Carrier() : null;
                return (value is [0, .. var middle, 4] ? middle : -1) + reads * 100;
            }
            """, """
            assert.equal(Run(true), 113);
            assert.equal(Run(false), -1);
            """);
    }

    [TestMethod]
    [DataRow("public static bool Run<T>(object value) => value is T;", "generic type test")]
    [DataRow("public static T Run<T>(object value) where T : class => value as T;", "generic cast")]
    public async Task RuntimeGenericPattern_OpaqueValuesRequireStaticCompatibility(string source, string diagnostic)
    {
        var converter = CreateConverter(source, out var model);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains(diagnostic, error.Message);
        Assert.StartsWith("value", model.SyntaxTree.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task RuntimeGenericPattern_CompatibleNullableValuesRespectNull()
    {
        await AssertJavaScriptAsync("""
            private static bool Matches<T>(T? value) where T : struct => value is T;
            public static bool Run(bool exists) => Matches(exists ? 3 : (int?)null);
            """, """
            assert.equal(Run(true), true);
            assert.equal(Run(false), false);
            """);
    }

    [TestMethod]
    public async Task SourceInterfacePattern_FoldsClosedNullableAndReferenceTypes()
    {
        await AssertJavaScriptAsync("""
            public interface IMarker { }
            public readonly record struct Marker(int Value) : IMarker;
            public sealed class Reference : IMarker { }
            private static bool FromNullable(Marker? marker) => marker is IMarker;
            private static bool FromReference(Reference marker) => marker is IMarker;
            private static bool FromNull() => (object)null is IMarker;

            public static int Run(bool exists)
            {
                Marker? marker = exists ? new Marker(7) : (Marker?)null;
                Reference reference = exists ? new Reference() : null;
                return (FromNullable(marker) ? 1 : 0) + (FromReference(reference) ? 2 : 0) + (FromNull() ? 4 : 0);
            }
            """, """
            assert.equal(Run(true), 3);
            assert.equal(Run(false), 0);
            """);
    }

    [TestMethod]
    public async Task RecursiveRecordPattern_NullableValueAndInheritedRecordPreservePropertyBindings()
    {
        await AssertJavaScriptAsync("""
            public record Base(int Value);
            public sealed record Derived(int Value, int Extra) : Base(Value);
            public readonly record struct Point(int Value);
            private static int Read(in Point? point) => point is Point(7) ? 1 : 0;
            public static int Run(bool exists)
            {
                Point? point = exists ? new Point(7) : (Point?)null;
                Derived record = exists ? new Derived(4, 8) : null;
                return Read(in point) + (record is Base { Value: 4 } ? 2 : 0);
            }
            """, """
            assert.equal(Run(true), 3);
            assert.equal(Run(false), 0);
            """);
    }

    [TestMethod]
    public async Task SourceInterfacePattern_UsesNarrowedInputAndRejectsExactUnrelatedValue()
    {
        await AssertJavaScriptAsync("""
            public interface IMarker { }
            public sealed class Marked : IMarker { }
            public sealed class Unrelated { }
            private static bool Narrow(object value) => value is Marked and IMarker;
            private static bool Exact() => (object)new Unrelated() is IMarker;
            public static int Run(bool exists)
            {
                object value = exists ? new Marked() : null;
                return (Narrow(value) ? 1 : 0) + (Exact() ? 2 : 0);
            }
            """, """
            assert.equal(Run(true), 1);
            assert.equal(Run(false), 0);
            """);
    }

    [TestMethod]
    public async Task PatternSwitch_UsesDefaultWhenNoPatternMatches()
    {
        await AssertJavaScriptAsync("""
            public static int Run(int input)
            {
                switch (input)
                {
                    case > 5: return 90;
                    default: return 17;
                }
            }
            """, """
            assert.equal(Run(6), 90);
            assert.equal(Run(5), 17);
            """);
    }

    [TestMethod]
    public async Task AwaitUsing_UsesParameterlessPublicDisposalWhenOverloadsArePresent()
    {
        await AssertJavaScriptAsync("""
            private static string trace = "";
            public sealed class Resource
            {
                public static System.Threading.Tasks.Task DisposeAsync(int mode)
                {
                    trace += "S";
                    return System.Threading.Tasks.Task.CompletedTask;
                }
                public System.Threading.Tasks.Task DisposeAsync(string mode)
                {
                    trace += "A";
                    return System.Threading.Tasks.Task.CompletedTask;
                }
                public System.Threading.Tasks.Task DisposeAsync<T>()
                {
                    trace += "G";
                    return System.Threading.Tasks.Task.CompletedTask;
                }
                public async System.Threading.Tasks.Task DisposeAsync()
                {
                    trace += "D";
                    await System.Threading.Tasks.Task.CompletedTask;
                    trace += "F";
                }
            }
            public static async System.Threading.Tasks.Task<string> Run(bool exists)
            {
                trace = "";
                Resource resource = exists ? new Resource() : null;
                await using (resource) { trace += "B"; }
                return trace;
            }
            """, """
            assert.equal(await Run(true), "BDF");
            assert.equal(await Run(false), "B");
            """);
    }

    [TestMethod]
    [DataRow("public sealed record Item(int Number); public static Item Run(object value) => value as Item;", "typed assignment")]
    [DataRow("public sealed class Item { public object Value => 3; } public static bool Run(Item value) => value is { Value: int };", "inside a nested pattern")]
    [DataRow("public interface IMarker { } public static bool Run(object value) => value is IMarker;", "Cannot prove interface compatibility")]
    public async Task Pattern_UnsupportedRuntimeIdentityReportsActionableDiagnostic(string source, string diagnostic)
    {
        var converter = CreateConverter(source, out _);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);
        Assert.Contains(diagnostic, error.Message);
    }

    [TestMethod]
    public async Task SwitchGoto_PreservesOutVariableScopeAndNestedPatternSelection()
    {
        await AssertJavaScriptAsync("""
            private static void Read(out int value) => value = 7;
            public static int Run(int input)
            {
                switch (input)
                {
                    case 0:
                        Read(out var value);
                        switch (value)
                        {
                            case > 5: break;
                            default: return value;
                        }
                        goto case 1;
                    case 1: return 21;
                    default: goto case 0;
                }
            }
            """, """
            assert.equal(Run(0), 21);
            assert.equal(Run(9), 21);
            """);
    }

    private static AstConverter CreateConverter(string body, out SemanticModel model)
    {
        var tree = CSharpSyntaxTree.ParseText($"public static class Fixture {{ {body} }}",
            TestMetadataReferences.PreviewParseOptions, "control-flow.cs");
        var compilation = CSharpCompilation.Create("ControlFlow", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        model = compilation.GetSemanticModel(tree);
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, model);
    }

    private static async Task AssertJavaScriptAsync(string body, string assertions, bool requiresClrCatalog = false)
    {
        var module = await CreateConverter(body, out _).Convert();
        Assert.IsNotNull(module);
        var directory = Path.Combine(RepositoryTemp.Root, "jazor-control-flow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            if (requiresClrCatalog)
                await SemanticWalkerEnumerableElementAtTests.MaterializeRuntimeCatalogAsync(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "app.mjs"), module.ToKnRECMAScript());
            var testPath = Path.Combine(directory, "test.mjs");
            await File.WriteAllTextAsync(testPath, $$"""
                import { Run } from './app.mjs';
                import assert from 'node:assert/strict';
                globalThis.__jazorTest('control flow', async () => {
                    {{assertions}}
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(directory, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
