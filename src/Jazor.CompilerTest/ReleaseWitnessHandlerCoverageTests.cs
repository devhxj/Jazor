using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ReleaseWitnessHandlerCoverageTests
{
    [TestMethod]
    [DataRow("public Handler(int literal, int formatted) : this() { }", DisplayName = "Delegating constructor")]
    [DataRow("public Handler(int literal, int formatted, params int[] rest) { }", DisplayName = "Variadic constructor")]
    [DataRow("public Handler(int literal, int formatted, out int value) { value = 0; }", DisplayName = "Non-boolean out parameter")]
    [DataRow("public Handler(int literal, int formatted, out bool value, int mode) { value = true; }", DisplayName = "Non-trailing validity output")]
    public void StatelessHandler_RejectsConstructorsOutsideTheInterpolationProtocol(string constructor)
    {
        var compilation = Compile($$"""
            using System.Runtime.CompilerServices;
            [InterpolatedStringHandler]
            public struct Handler
            {
                {{constructor}}
                public void AppendLiteral(string value) { }
            }
            """);

        Assert.IsFalse(StatelessSourceHandler.CanLower(compilation.GetTypeByMetadataName("Handler")!));
    }

    [TestMethod]
    public void StatelessHandler_RejectsPrimaryConstructor()
    {
        var compilation = Compile("""
            using System.Runtime.CompilerServices;
            [InterpolatedStringHandler]
            public struct Handler(int literalLength, int formattedCount)
            {
                public void AppendLiteral(string value) { }
            }
            """);

        Assert.IsFalse(StatelessSourceHandler.CanLower(compilation.GetTypeByMetadataName("Handler")!));
    }

    [TestMethod]
    public void HandlerPlaceholder_VisitedWithoutItsConversion_ReportsAuthoredInterpolation()
    {
        var compilation = Compile("""
            using System.Runtime.CompilerServices;
            public static class Fixture
            {
                public static void Run() => Write(7, $"value");
                private static void Write(int mode, [InterpolatedStringHandlerArgument(nameof(mode))] Handler handler) { }

                [InterpolatedStringHandler]
                public sealed class Handler
                {
                    public Handler(int literal, int formatted, int mode) { }
                    public void AppendLiteral(string value) { }
                }
            }
            """);
        var tree = compilation.SyntaxTrees.Single();
        var interpolation = tree.GetRoot().DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Single();
        var invocation = interpolation.FirstAncestorOrSelf<InvocationExpressionSyntax>()!;
        var call = (IInvocationOperation)compilation.GetSemanticModel(tree).GetOperation(invocation)!;
        var placeholder = call.Descendants().OfType<IInterpolatedStringHandlerArgumentPlaceholderOperation>().Single();

        var failure = Assert.ThrowsExactly<OperationTransformationException>(
            () => new SemanticWalker(true).Visit(placeholder, new SenseArgument()));
        Assert.Contains("outside their bound handler conversion", failure.Message);
    }

    [TestMethod]
    public void BoxingWitness_TracksReturnedDelegateAcrossLocalBindings()
    {
        var compilation = Compile("""
            using System;
            public static class Fixture
            {
                public static Func<object> Boxes<T>(T value)
                {
                    Func<object> result = () => value;
                    ref Func<object> alias = ref result;
                    alias = () => value;
                    return result;
                }

                public static Func<object> Skips<T>(T value)
                {
                    Func<object> result = () => value;
                    result = () => new object();
                    int ignored = 3;
                    return result;
                }

                public static Func<object> Unrelated<T>(T value)
                {
                    Func<object> inner = () => value;
                    return () => new object();
                }
            }
            """);
        var fixture = compilation.GetTypeByMetadataName("Fixture")!;
        var witness = new GenericRuntimeWitness(compilation, fixture);

        Assert.IsTrue(witness.BoxesTypeParameter(fixture.GetMembers("Boxes").OfType<IMethodSymbol>().Single()));
        Assert.IsFalse(witness.BoxesTypeParameter(fixture.GetMembers("Skips").OfType<IMethodSymbol>().Single()));
        Assert.IsFalse(witness.BoxesTypeParameter(fixture.GetMembers("Unrelated").OfType<IMethodSymbol>().Single()));
    }

    private static CSharpCompilation Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("WitnessHandlerContracts", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(diagnostic => diagnostic.ToString())));
        return compilation;
    }
}
