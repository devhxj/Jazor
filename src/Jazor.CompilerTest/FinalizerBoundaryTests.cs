using Jazor.Compiler;
using Jazor.ComplierTest;
using Jazor.NodeHost;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class FinalizerBoundaryTests
{
    [TestMethod]
    [DataRow(false, DisplayName = "Run-time class includes the finalizer as a member")]
    [DataRow(true, DisplayName = "Run-time member filter excludes the finalizer")]
    public async Task Convert_FinalizerReportsAuthoredDeclaration(bool filterFinalizer)
    {
        var converter = CreateConverter(
            """
            public static class Fixture
            {
                public sealed class Resource
                {
                    ~Resource() { }
                }

                public static object Run() => new Resource();
            }
            """,
            filterFinalizer
                ? AstConverterOptions.Default with
                {
                    RuntimeMemberFilter = static member => member is not IMethodSymbol { MethodKind: MethodKind.Destructor }
                }
                : null);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(
            async () => await converter.Convert());

        Assert.AreEqual(SymbolKind.Method, failure.Kind);
        Assert.Contains("CLR finalizers cannot be lowered to JavaScript", failure.Message);
        Assert.Contains("IDisposable with using", failure.Message);
        Assert.Contains("explicit lifecycle cleanup", failure.Message);
        var location = failure.SourceLocation;
        Assert.IsNotNull(location.SourceTree);
        Assert.AreEqual("finalizer-boundary.cs", location.SourceTree.FilePath);
        Assert.AreEqual("~Resource() { }", location.SourceTree.GetText().ToString(location.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_ExplicitCleanupAndUsingDisposeOnceInOrder()
    {
        var converter = CreateConverter("""
            using System;

            public static class Fixture
            {
                private static string trace = "";

                public sealed class Resource : IDisposable
                {
                    private readonly string name;

                    public Resource(string name)
                    {
                        this.name = name;
                        trace += "open:" + name + ";";
                    }

                    public void Dispose() => trace += "close:" + name + ";";
                }

                public static string Run()
                {
                    trace = "";
                    using (var scoped = new Resource("scoped"))
                    {
                        var manual = new Resource("manual");
                        manual.Dispose();
                        trace += "body;";
                    }
                    return trace;
                }
            }
            """);
        var module = await converter.Convert();
        Assert.IsNotNull(module);

        var root = Path.Combine(RepositoryTemp.Root, "jazor-finalizer-boundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.mjs"), module.ToKnRECMAScript());
            var testPath = Path.Combine(root, "test.mjs");
            await File.WriteAllTextAsync(testPath, """
                import { Run } from './app.mjs';
                globalThis.__jazorTest('explicit and scoped disposal', () => {
                  const actual = Run();
                  const expected = 'open:scoped;open:manual;close:manual;body;close:scoped;';
                  if (actual !== expected) throw new Error(`Expected ${expected}, got ${actual}`);
                });
                """);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NodeModuleRunner.RunAsync(root, testPath, cancellationToken: timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AstConverter CreateConverter(string source, AstConverterOptions? options = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, "finalizer-boundary.cs");
        var compilation = CSharpCompilation.Create("FinalizerBoundary", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static error => error.ToString())));
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree), options);
    }
}
