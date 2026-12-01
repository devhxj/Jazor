using Microsoft.CodeAnalysis;

namespace Jolt.Compiler.Test;

[TestClass]
public sealed class LoweringDiagnosticTests
{
    [TestMethod]
    [DataRow("private sealed record Options { public Options(int n) { Value = n; } public int Value { get; init; } }",
        "[|new Options(2)|].Value", "Use positional data initialization", DisplayName = "Executable record constructor")]
    [DataRow("private record struct Counter(int Value);",
        "[|new Counter(2)|].Value", "Use a readonly record struct", DisplayName = "Mutable record struct")]
    [DataRow("private interface IRead { int Read() => 2; } private class Reader : IRead { }",
        "[|((IRead)new Reader()).Read()|]", "Provide a concrete class implementation", DisplayName = "Default interface method")]
    [DataRow("private interface IRead { int Read(); } private class Reader : IRead { int IRead.[|Read|]() => 2; }",
        "((IRead)new Reader()).Read()", "Provide a public implementation", DisplayName = "Explicit interface method")]
    [DataRow("private class Parent { public Parent() { Read(); } public virtual int Read() => 0; } private class Child : Parent { private int field [|= 7|]; public override int Read() => field; }",
        "new Child().Read()", "after construction", DisplayName = "Base constructor calls a derived override")]
    [DataRow("private class Parent { public Parent() { Observe(); } private void Observe() => Read(); public virtual int Read() => 0; } private class Child : Parent { private int field [|= 7|]; public override int Read() => ReadField(); private int ReadField() => field; }",
        "new Child().Read()", "after construction", DisplayName = "Base and derived helpers reach initialized storage")]
    [DataRow("private class Values<T> { public static int Value = 1; }",
        "[|Values<int>.Value|]", "explicit state owner", DisplayName = "Closed generic static storage")]
    [DataRow("public static T Add<T>(T a, T b) where T : System.Numerics.IAdditionOperators<T, T, T> => [|a + b|];",
        "Add(1, 2)", "provide a concrete overload", DisplayName = "Public constrained generic operator")]
    [DataRow("private class Work { public System.Runtime.CompilerServices.TaskAwaiter<int> GetAwaiter() => System.Threading.Tasks.Task.FromResult(1).GetAwaiter(); } private async System.Threading.Tasks.Task<int> Read(Work work) => [|await work|];",
        "1", "Task<T>", DisplayName = "Custom awaiter")]
    [DataRow("private async System.Threading.Tasks.Task<int> Read(dynamic work) => [|await work|];",
        "1", "runtime binder", DisplayName = "Dynamic await")]
    public async Task UnsupportedForm_ReportsSameReasonAndSourceInBuildAndEditor(string declarations, string expression, string advice)
    {
        var marked = $"<p>@Number</p>\n@code {{ {declarations} private int Number => {expression}; }}";
        var expectedStart = marked.IndexOf("[|", StringComparison.Ordinal);
        var expectedLength = marked.IndexOf("|]", StringComparison.Ordinal) - expectedStart - 2;
        var page = new JoltSource("Pages/Editor.jazor", marked.Replace("[|", "").Replace("|]", ""));
        var built = await JoltProjectCompiler.CompileAsync([page]);
        var editor = JoltProjectCompiler.AnalyzeEditor([page], new(), new HashSet<string> { page.Path }, null, default);

        Assert.IsEmpty(built.Modules);
        foreach (var diagnostics in new[] { built.Diagnostics, editor.Analysis.Diagnostics })
        {
            var diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("JOLT2001", diagnostic.Id);
            Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.AreEqual(page.Path, diagnostic.Location.GetMappedLineSpan().Path);
            Assert.Contains(advice, diagnostic.GetMessage());
            Assert.AreEqual(expectedStart, diagnostic.Location.SourceSpan.Start);
            Assert.AreEqual(expectedLength, diagnostic.Location.SourceSpan.Length);
        }
        Assert.AreEqual(built.Diagnostics[0].GetMessage(), editor.Analysis.Diagnostics[0].GetMessage());
    }

    [TestMethod]
    public async Task ClosedDelegateBoxesSharedStruct_ReportsSameRemediationInBuildAndEditor()
    {
        var value = new JoltSource("Value.cs", "namespace App; public readonly struct Value { public readonly int Number; }");
        const string call = "Make(new Value())";
        var page = new JoltSource("Editor.jazor", $$"""
            @code {
                private static System.Func<object> Make<T>(T value)
                {
                    System.Func<object> box = () => value;
                    var alias = box;
                    return alias;
                }
                private bool Read()
                {
                    var box = {{call}};
                    return object.ReferenceEquals(box(), box());
                }
            }
            """);
        var options = new JoltCompileOptions { CSharpSources = [value] };
        var built = await JoltProjectCompiler.CompileAsync([page], options);
        var editor = JoltProjectCompiler.AnalyzeEditor([page], options, new HashSet<string> { page.Path }, null, default);

        Assert.IsEmpty(built.Modules);
        foreach (var diagnostics in new[] { built.Diagnostics, editor.Analysis.Diagnostics })
        {
            var diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("JOLT2001", diagnostic.Id);
            Assert.AreEqual(page.Path, diagnostic.Location.GetMappedLineSpan().Path);
            Assert.AreEqual(call, page.Content.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
            Assert.Contains("Keep the value strongly typed", diagnostic.GetMessage());
        }
        Assert.AreEqual(built.Diagnostics[0].GetMessage(), editor.Analysis.Diagnostics[0].GetMessage());
    }

    [TestMethod]
    public async Task SharedSourceFailure_KeepsTheOriginalFileAndSpan()
    {
        var helper = new JoltSource("Models/State.cs", """
            namespace App;
            public sealed class State
            {
                public int Read() => new Entry(1).Number;
                private sealed record Entry
                {
                    public Entry(int input) { Number = input; }
                    public int Number { get; init; }
                }
            }
            """);
        var options = new JoltCompileOptions { CSharpSources = [helper] };
        var page = new JoltSource("App.jazor", "<p>@(new State().Read())</p>");
        var built = await JoltProjectCompiler.CompileAsync([page], options);
        var editor = JoltProjectCompiler.AnalyzeEditor([page], options, new HashSet<string> { page.Path }, null, default);

        foreach (var diagnostics in new[] { built.Diagnostics, editor.Analysis.Diagnostics })
        {
            var diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("JOLT2001", diagnostic.Id);
            Assert.AreEqual(helper.Path, diagnostic.Location.GetMappedLineSpan().Path);
            Assert.AreEqual("new Entry(1)", helper.Content.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
            var owner = Assert.ContainsSingle(diagnostic.AdditionalLocations);
            Assert.AreEqual(page.Path, owner.GetMappedLineSpan().Path);
        }
    }

    [TestMethod]
    public async Task BoxingSharedStruct_ReportsTheAuthoredConversion()
    {
        var options = new JoltCompileOptions { CSharpSources = [new("Value.cs",
            "namespace App; public readonly struct Value { public readonly int N; public Value(int n) => N = n; }")] };
        var page = new JoltSource("App.jazor", "@code { private object Box() => new Value(1); }");
        var editor = JoltProjectCompiler.AnalyzeEditor([page], options, new HashSet<string> { page.Path }, null, default);
        var built = await JoltProjectCompiler.CompileAsync([page], options);

        foreach (var diagnostics in new[] { editor.Analysis.Diagnostics, built.Diagnostics })
        {
            var error = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("JOLT2001", error.Id);
            Assert.AreEqual(page.Path, error.Location.GetMappedLineSpan().Path);
            Assert.AreEqual("new Value(1)", page.Content.Substring(error.Location.SourceSpan.Start, error.Location.SourceSpan.Length));
            Assert.Contains("Keep the value strongly typed", error.GetMessage());
        }
    }

    [TestMethod]
    public void SharedSourceWithUnresolvedCall_ReportsTheBindingError()
    {
        var helper = new JoltSource("Models/State.cs", "namespace App; public class State { public int Read() => Missing(); }");
        var page = new JoltSource("App.jazor", "<p>@(new State().Read())</p>");
        var options = new JoltCompileOptions { CSharpSources = [helper] };
        var snapshot = JoltProjectCompiler.AnalyzeEditor([page], options, new HashSet<string> { page.Path }, null, default);
        var diagnostic = Assert.ContainsSingle(snapshot.Analysis.Diagnostics);
        Assert.AreEqual("CS0103", diagnostic.Id);
        Assert.AreEqual(helper.Path, diagnostic.Location.GetMappedLineSpan().Path);
        Assert.AreEqual("Missing", helper.Content.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        Assert.AreEqual(page.Path, Assert.ContainsSingle(diagnostic.AdditionalLocations).GetMappedLineSpan().Path);
    }

    [TestMethod]
    public void CrossComponentExtensionBodyEdit_RefreshesTheSourceDiagnostic()
    {
        var page = new JoltSource("App.jazor", "<p>@(1.Read())</p>");
        var extension = new JoltSource("Extensions.jazor",
            "@code { public static int Read(this int value) { dynamic item = value; return (int)item; } }");
        var paths = new HashSet<string> { page.Path };
        var snapshot = JoltProjectCompiler.AnalyzeEditor([page, extension], new(), paths, null, default);
        var diagnostic = Assert.ContainsSingle(snapshot.Analysis.Diagnostics);
        Assert.AreEqual("JOLT2001", diagnostic.Id);
        Assert.AreEqual(extension.Path, diagnostic.Location.GetMappedLineSpan().Path);
        Assert.AreEqual("(int)item", extension.Content.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));

        var fixedExtension = extension with { Content = "@code { public static int Read(this int value) { return value; } }" };
        var corrected = JoltProjectCompiler.AnalyzeEditor([page, fixedExtension], new(), paths, snapshot.State, default);
        var remaining = Assert.ContainsSingle(corrected.Analysis.Diagnostics);
        Assert.AreEqual(extension.Path, remaining.Location.GetMappedLineSpan().Path);
        Assert.Contains("Move the shared method to a shared .cs file", remaining.GetMessage());

        var options = new JoltCompileOptions { CSharpSources = [new("Extensions.cs",
            "namespace App; public static class Extensions { public static int Read(this int value) => value; }")] };
        var moved = JoltProjectCompiler.AnalyzeEditor([page, extension with { Content = "<p />" }], options, paths, corrected.State, default);
        Assert.IsEmpty(moved.Analysis.Diagnostics, string.Join(Environment.NewLine, moved.Analysis.Diagnostics));
    }
}
