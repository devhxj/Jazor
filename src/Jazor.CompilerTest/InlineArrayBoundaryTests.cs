using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class InlineArrayBoundaryTests
{
    [TestMethod]
    [DataRow("return data[0];", "data[0]", "Inline array access")]
    [DataRow("return data[3];", "data[3]", "Inline array access")]
    [DataRow("return data[index];", "data[index]", "Inline array access")]
    [DataRow("data[index] = 7; return 0;", "data[index]", "Inline array access")]
    [DataRow("Buffer copy = data; return 0;", "data", "Inline array values")]
    [DataRow("data = other; return 0;", "data = other", "Inline array values")]
    [DataRow("Buffer copy = default(Buffer); return 0;", "default(Buffer)", "Inline array defaults")]
    [DataRow("Buffer copy = new Buffer(); return 0;", "new Buffer()", "Inline array values")]
    [DataRow("var buffers = new Buffer[2]; return 0;", "new Buffer[2]", "Inline array defaults")]
    [DataRow("Span<int> span = data; return 0;", "data", "Inline array conversions")]
    [DataRow("ReadOnlySpan<int> span = data; return 0;", "data", "Inline array conversions")]
    [DataRow("Span<int> span = stackalloc int[4]; return 0;", "stackalloc int[4]", "Span and ReadOnlySpan stackalloc")]
    public async Task UnsupportedStorage_ReportsDiagnosticAtAuthoredUse(string body, string expression, string message)
    {
        var compilation = CreateCompilation(body);
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        var tree = compilation.SyntaxTrees.Single();
        var converter = new AstConverter(compilation.GetTypeByMetadataName("M")!, compilation.GetSemanticModel(tree));

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => converter.Convert());

        Assert.AreSame(tree, failure.SourceLocation.SourceTree);
        Assert.AreEqual(expression, tree.GetText().ToString(failure.SourceLocation.SourceSpan));
        StringAssert.Contains(failure.Message, message, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("-1")]
    [DataRow("4")]
    public void ConstantIndexOutsideInlineArray_RoslynReportsBoundsError(string index)
    {
        var compilation = CreateCompilation($"return data[{index}];");
        var error = compilation.GetDiagnostics().Single(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.AreEqual("CS9166", error.Id);
        Assert.AreEqual(index, compilation.SyntaxTrees.Single().GetText().ToString(error.Location.SourceSpan));
    }

    private static CSharpCompilation CreateCompilation(string body)
    {
        var tree = CSharpSyntaxTree.ParseText($$"""
            using System;
            using System.Runtime.CompilerServices;

            [InlineArray(4)]
            public struct Buffer
            {
                private int _element0;
            }

            public static class M
            {
                public static int Run(Buffer data, Buffer other, int index)
                {
                    {{body}}
                }
            }
            """, TestMetadataReferences.PreviewParseOptions, "inline-array.cs");
        return CSharpCompilation.Create("InlineArray", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}
