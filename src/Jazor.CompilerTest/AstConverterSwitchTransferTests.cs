using System.Runtime.Loader;
using Acornima.Ast;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class AstConverterSwitchTransferTests
{
    [TestMethod]
    public async Task Convert_ConstantSwitchTransfers_MatchClrSelectionCleanupAndScope()
    {
        var compilation = Compile("""
            public static int Run(int input)
            {
                int trace = 0;
                int Read() { trace = trace * 10 + 1; return input; }
                switch (Read())
                {
                    default:
                        trace = trace * 10 + 8;
                        goto case 5;
                    case 0:
                    {
                        int step = 2;
                        trace = trace * 10 + step;
                        try { goto case 2; }
                        finally { trace = trace * 10 + 3; }
                    }
                    case 1:
                    case 2:
                    {
                        int step = 4;
                        trace = trace * 10 + step;
                        while (true)
                        {
                            if (input == 0)
                                goto default;
                            break;
                        }
                        goto case 5;
                    }
                    case 5:
                        trace = trace * 10 + 9;
                        break;
                }
                switch (input)
                {
                    case 0: return trace;
                    default: return trace * 10;
                }
            }

            public static int RunUnmatched(int input)
            {
                int trace = 1;
                switch (input)
                {
                    case 10: goto case 20;
                    case 20: trace = 2; break;
                }
                return trace;
            }
            """);
        await AssertMatchesClr(compilation, [0, 1, 2, 5, 10, 20, 42], "Run", "RunUnmatched");
    }

    [TestMethod]
    public async Task Convert_LabelGoto_MatchesClrForwardBackwardAndCleanup()
    {
        var compilation = Compile("""
            public static int Run(int input)
            {
                int trace = 0;
                if (input < 0)
                    goto done;
                start:
                    trace = trace * 10 + 1;
                    input--;
                while (input > 0)
                {
                    try { goto start; }
                    finally { trace = trace * 10 + 2; }
                }
                switch (trace)
                {
                    case int n when n > 0:
                        goto done;
                    default:
                        break;
                }
                trace = 5;
                done:
                finished:
                    return trace * 10 + 3;
            }

            public static int RunInsideTry(int input)
            {
                int trace = 1;
                try
                {
                    if (input > 0)
                        goto done;
                    trace *= 2;
                    done:
                        trace += 3;
                }
                finally { trace *= 10; }
                return trace;
            }
            """);
        await AssertMatchesClr(compilation, [-1, 0, 1, 3], "Run", "RunInsideTry");
    }

    [TestMethod]
    public async Task Convert_LabelTransfersInsideCatchAndFinally_MatchClrCleanupOrder()
    {
        var compilation = Compile("""
            public static int Run(int input)
            {
                int trace = 1;
                try
                {
                    if (input >= 0) throw new System.Exception();
                }
                catch
                {
                    if (input == 0) goto caught;
                    trace = 2;
                    caught: trace = trace * 10 + 3;
                    if (input == 1) goto done;
                }
                finally
                {
                    if (input == 2) goto cleanup;
                    trace = trace * 10 + 4;
                    cleanup: trace = trace * 10 + 5;
                }
                trace = trace * 10 + 6;
                done: return trace;
            }
            """);

        await AssertMatchesClr(compilation, [-1, 0, 1, 2], "Run");
    }

    [TestMethod]
    public async Task Convert_NestedDispatchers_PreserveEnclosingLoopBranchesAndCleanup()
    {
        var compilation = Compile("""
            public static int Run(int input)
            {
                int trace = 0;
                outer:
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        switch (input)
                        {
                            case 0: goto default;
                            default:
                            {
                                again:
                                trace = trace * 10 + 1;
                                if (trace == 1) goto again;
                                try
                                {
                                    if (input == 0) continue;
                                    if (input == 1) break outer;
                                    continue outer;
                                }
                                finally { trace = trace * 10 + 2; }
                            }
                        }
                    }
                    finally { trace = trace * 10 + 3; }
                }
                return trace;
            }

            public static int RunLabelBreak(int input)
            {
                int trace = 0;
                foreach (int value in new[] { 1, 2, 3 })
                {
                    again:
                    trace = trace * 10 + value;
                    if (trace == 1) goto again;
                    try
                    {
                        if (value == input) break;
                        continue;
                    }
                    finally { trace = trace * 10 + 4; }
                }
                return trace;
            }
            public static int RunNamedLabel(int input)
            {
                int trace = 0;
                if (input == 0) goto outer;
                trace = 1;
                outer:
                for (int i = 0; i < 3; ++i)
                {
                    switch (input)
                    {
                        case 0: goto default;
                        default:
                            trace += i + 1;
                            if (i == 1 && input == 1) break outer;
                            continue outer;
                    }
                }
                return trace;
            }
            """);
        await AssertMatchesClr(compilation, [0, 1, 2], "Run", "RunLabelBreak", "RunNamedLabel");
    }

    [TestMethod]
    public async Task Convert_LabelDispatcherBreak_ExitsTheEnclosingSwitchAfterFinally()
    {
        var compilation = Compile("""
            public static int Run(int input)
            {
                int trace = 0;
                switch (input)
                {
                    case 0: goto case 1;
                    case 1:
                    {
                        retry:
                        trace = trace * 10 + 1;
                        if (trace == 1) goto retry;
                        try { break; }
                        finally { trace = trace * 10 + 2; }
                    }
                    default:
                        trace = 3;
                        break;
                }
                switch (trace)
                {
                    case int n when n == 112:
                    {
                        retryPattern:
                        trace++;
                        if (trace == 113) goto retryPattern;
                        break;
                    }
                    default:
                        break;
                }
                return trace;
            }
            """);
        await AssertMatchesClr(compilation, [0, 1, 2], "Run");
    }

    [TestMethod]
    public async Task Convert_PatternSwitch_PreservesNestedBreakAndDeferredDefault()
    {
        var compilation = Compile("""
            static int Mark(int value, ref int trace)
            {
                trace = trace * 10 + value;
                return value;
            }

            public static int Run(int input)
            {
                int trace = 0;
                switch (Mark(input, ref trace))
                {
                    default:
                        trace = trace * 10 + 9;
                        break;
                    case int n when Mark(2, ref trace) == n:
                        try
                        {
                            if (n == 2) break;
                            trace = 999;
                        }
                        finally { trace = trace * 10 + 3; }
                        break;
                }
                return trace;
            }
            """);
        await AssertMatchesClr(compilation, [0, 1, 2], "Run");
    }

    [TestMethod]
    public async Task Convert_PatternSwitchBreak_DisposesResourceBeforeFollowingStatement()
    {
        var compilation = Compile("""
            private static int trace;

            public sealed class Resource : System.IDisposable
            {
                public void Dispose() { trace = trace * 10 + 2; }
            }

            public static int Run(int input)
            {
                trace = 0;
                switch (input)
                {
                    case int n when n > 0:
                    {
                        using var resource = new Resource();
                        trace = trace * 10 + 1;
                        break;
                    }
                    default:
                        trace = 4;
                        break;
                }
                return trace * 10 + 3;
            }
            """);
        await AssertMatchesClr(compilation, [0, 1], "Run");
    }

    private static async Task AssertMatchesClr(CSharpCompilation compilation, int[] inputs, params string[] methodNames)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        image.Position = 0;
        var context = new AssemblyLoadContext("switch-transfer", isCollectible: true);
        try
        {
            var type = context.LoadFromStream(image).GetType("Fixture")!;
            var assertions = new List<string>();
            foreach (var methodName in methodNames)
            {
                var method = type.GetMethod(methodName)!;
                foreach (var input in inputs)
                {
                    var expected = (int)method.Invoke(null, [input])!;
                    assertions.Add(FormattableString.Invariant($"assert.equal({methodName}({input}), {expected});"));
                }
            }

            var script = (await Convert(compilation))!.ToKnRECMAScript();
            Assert.AreEqual(script, (await Convert(compilation))!.ToKnRECMAScript());
            var root = Path.Combine(RepositoryTemp.Root, "switch-transfer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), script);
                var testPath = Path.Combine(root, "test.mjs");
                await File.WriteAllTextAsync(testPath, $$"""
                    import { {{string.Join(", ", methodNames)}} } from './app.mjs';
                    import assert from 'node:assert/strict';
                    globalThis.__jazorTest('CLR branch transfers', () => {
                    """ + Environment.NewLine + string.Join(Environment.NewLine, assertions) + Environment.NewLine + "});");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
        finally
        {
            context.Unload();
        }
    }

    [TestMethod]
    [DataRow("switch (input) { case int n when n == 0: goto default; default: break; }",
        "constant-only switch", DisplayName = "Pattern section")]
    [DataRow("switch (input) { case 0: int x = 1; goto default; default: x = 2; return x; }",
        "local variables scoped to one section", DisplayName = "Local storage referenced across sections")]
    public async Task Convert_UnsupportedSwitchTransfer_ReportsTheAuthoredGoto(string body, string message)
    {
        var compilation = Compile($"public static int Run(int input) {{ {body} return 0; }}");
        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Convert(compilation));
        Assert.Contains(message, failure.Message);
        var location = failure.SourceLocation;
        Assert.AreEqual("switch-transfer.cs", location.SourceTree!.FilePath);
        Assert.AreEqual("goto default;", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    [DataRow("switch (input) { case 0: goto default; default: break; }", DisplayName = "Switch transfer origin")]
    [DataRow("if (input == 0) goto done; input++; done: return;", DisplayName = "Label transfer origin")]
    public async Task Convert_Transfer_AnchorsGeneratedContinueToGoto(string body)
    {
        var compilation = Compile($"public static void Run(int input) {{ {body} }}");
        var module = await Convert(compilation);
        Assert.IsNotNull(module);
        var transfer = FindContinues(module).Single();
        var syntax = compilation.SyntaxTrees.Single().GetRoot().DescendantNodes().OfType<GotoStatementSyntax>().Single();
        var span = syntax.GetLocation().GetMappedLineSpan();
        Assert.AreEqual(new SourceOrigin(span.Path, span.StartLinePosition.Line, span.StartLinePosition.Character,
            span.EndLinePosition.Line, span.EndLinePosition.Character), transfer.UserData);

        static IEnumerable<ContinueStatement> FindContinues(Node node)
        {
            if (node is ContinueStatement @continue)
                yield return @continue;
            foreach (var child in node.ChildNodes)
                foreach (var statement in FindContinues(child))
                    yield return statement;
        }
    }

    private static CSharpCompilation Compile(string body)
    {
        var tree = CSharpSyntaxTree.ParseText($"public static class Fixture {{ {body} }}",
            TestMetadataReferences.PreviewParseOptions, "switch-transfer.cs");
        var compilation = CSharpCompilation.Create("SwitchTransfer", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return compilation;
    }

    private static Task<Acornima.Ast.Module?> Convert(CSharpCompilation compilation)
        => new AstConverter(compilation.GetTypeByMetadataName("Fixture")!,
            compilation.GetSemanticModel(compilation.SyntaxTrees.Single())).Convert();
}
