using Acornima;
using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class StackAllocationBoundaryTests
{
    [TestMethod]
    [DataRow("int* data = stackalloc int[3]; data[0] = 7; return data[0];", "stackalloc int[3]", "Pointer-target stackalloc")]
    [DataRow("var data = stackalloc int[0]; return 0;", "stackalloc int[0]", "Pointer-target stackalloc")]
    [DataRow("int* data = stackalloc int[] { 1, 2 }; return data[0];", "stackalloc int[] { 1, 2 }", "Pointer-target stackalloc")]
    [DataRow("int* data = stackalloc[] { 1, 2 }; return data[0];", "stackalloc[] { 1, 2 }", "Pointer-target stackalloc")]
    [DataRow("void* data = stackalloc int[3]; return 0;", "stackalloc int[3]", "Pointer-target stackalloc")]
    [DataRow("Span<int> data = stackalloc int[3]; return data.Length;", "stackalloc int[3]", "Span and ReadOnlySpan stackalloc")]
    [DataRow("Span<int> data = stackalloc int[0]; return data.Length;", "stackalloc int[0]", "Span and ReadOnlySpan stackalloc")]
    [DataRow("Span<int> data = stackalloc int[] { 1, 2 }; data[0] = 7; return data[0];", "stackalloc int[] { 1, 2 }", "Span and ReadOnlySpan stackalloc")]
    [DataRow("ReadOnlySpan<int> data = stackalloc[] { 1, 2 }; return data[0];", "stackalloc[] { 1, 2 }", "Span and ReadOnlySpan stackalloc")]
    [DataRow("scoped Span<int> data; data = stackalloc int[1]; data[0] = 7; return data[0];", "stackalloc int[1]", "Span and ReadOnlySpan stackalloc")]
    [DataRow("return (stackalloc[] { 1, 2 })[0];", "stackalloc[] { 1, 2 }", "Span and ReadOnlySpan stackalloc")]
    public async Task StackAllocation_ReportsSpecificDiagnosticAtAllocation(string body, string expression, string message)
    {
        var compilation = CreateCompilation("public static unsafe int Run() { " + body + " }");
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => CreateConverter(compilation).Convert());

        Assert.AreEqual(OperationKind.None, error.Kind);
        Assert.AreSame(compilation.SyntaxTrees.Single(), error.SourceLocation.SourceTree);
        Assert.AreEqual(expression, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
        StringAssert.Contains(error.Message, message, StringComparison.Ordinal);
        StringAssert.Contains(error.Message, "Use an ordinary array or a typed host buffer", StringComparison.Ordinal);
    }

    [TestMethod]
    public void EscapingStackSpan_RoslynRejectsTheAllocation()
    {
        const string expression = "stackalloc int[1]";
        var compilation = CreateCompilation("public static Span<int> Run() => " + expression + ";", requireValidSource: false);
        var error = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Single();

        Assert.AreEqual("CS8353", error.Id);
        Assert.AreEqual(expression, error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
    }

    [TestMethod]
    public async Task OrdinaryArrays_SupportInitializationAndIndexedStorage()
    {
        var compilation = CreateCompilation("""
            public static int Run(int index)
            {
                var data = new[] { 1, 2 };
                data[index] = 7;
                return data[index] + new int[0].Length;
            }
            """);
        var module = await CreateConverter(compilation).Convert();

        Assert.IsNotNull(module);
        var javaScript = module.ToKnRECMAScript();
        StringAssert.Contains(javaScript, "[1, 2]", StringComparison.Ordinal);
        StringAssert.Contains(javaScript, "data[index] = 7", StringComparison.Ordinal);
        StringAssert.Contains(javaScript, "return data[index]", StringComparison.Ordinal);
    }

    private static AstConverter CreateConverter(CSharpCompilation compilation) =>
        new(compilation.GetTypeByMetadataName("M")!, compilation.GetSemanticModel(compilation.SyntaxTrees.Single()));

    private static CSharpCompilation CreateCompilation(string declaration, bool requireValidSource = true)
    {
        var tree = CSharpSyntaxTree.ParseText("using System; public static class M { " + declaration + " }",
            TestMetadataReferences.PreviewParseOptions, "stack-allocation.cs");
        var compilation = CSharpCompilation.Create("StackAllocation", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        if (requireValidSource)
            Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray());
        return compilation;
    }
}
