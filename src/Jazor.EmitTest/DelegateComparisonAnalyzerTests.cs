using Basic.Reference.Assemblies;
using ECMAScript;
using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Jazor.EmitTest;

[TestClass]
public sealed class DelegateComparisonAnalyzerTests
{
    [TestMethod]
    public async Task AnalyzeAndEmit_DeepRuntimeClassEvent_AcceptDeclarationAndUse()
    {
        const string source = """
            using System;
            using ECMAScript;
            [ECMAScriptModule("events.mjs")]
            public static class Events
            {
                public class Container
                {
                    public class Inner
                    {
                        private event Action? Changed;
                        public void Add(Action handler) => Changed += handler;
                        public void Remove(Action handler) => Changed -= handler;
                        public void Raise() => Changed?.Invoke();
                    }
                }

                public static int Run()
                {
                    var value = 0;
                    Action handler = () => value++;
                    var inner = new Container.Inner();
                    inner.Add(handler);
                    inner.Raise();
                    inner.Remove(handler);
                    return value;
                }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "events.cs");
        var compilation = CSharpCompilation.Create("Events", [tree],
            Net110.References.All.Cast<MetadataReference>().Append(
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));

        var driver = CSharpGeneratorDriver.Create(new ESGenerator().AsSourceGenerator()).RunGenerators(compilation);
        var result = driver.GetRunResult();
        Assert.IsEmpty(result.Diagnostics, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.Contains("class Inner", result.GeneratedTrees.Single().GetText().ToString());

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();
        Assert.IsEmpty(diagnostics, string.Join(Environment.NewLine, diagnostics));
    }

    [TestMethod]
    public async Task Analyze_EventSnapshotEquality_AcceptsConcreteTypesAndReportsErasedComparison()
    {
        const string source = """
            using System;
            using ECMAScript;
            [ECMAScriptModule("events.mjs")]
            public static class Events
            {
                public sealed class Emitter
                {
                    public event Action? Changed;
                    public bool IsEmpty() => Changed == default(Action);
                    public bool Matches(Action handler) => Changed == handler;
                    public bool Compare(Emitter other)
                    {
                        var snapshot = Changed;
                        var second = other.Changed;
                        return snapshot != second;
                    }
                }

                public static bool IsEmpty<T>(T? handler) where T : Delegate => handler == null;
                public static bool CompareErased(Delegate left, Delegate right) => left == right;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source, path: "events.cs");
        var compilation = CSharpCompilation.Create("Events", [tree],
            Net110.References.All.Cast<MetadataReference>().Append(
                MetadataReference.CreateFromFile(typeof(ECMAScriptModuleAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var diagnostics = await compilation.WithAnalyzers([new Jazor.Analyzer.Analyzer()]).GetAnalyzerDiagnosticsAsync();
        Assert.HasCount(1, diagnostics, string.Join(Environment.NewLine, diagnostics));
        CollectionAssert.AreEqual(new[] { "left == right" },
            diagnostics.OrderBy(d => d.Location.SourceSpan.Start).Select(d =>
            {
                Assert.AreEqual("JAZOR001", d.Id);
                Assert.Contains("invocation lists", d.GetMessage());
                return tree.GetText().ToString(d.Location.SourceSpan);
            }).ToArray());
    }
}
