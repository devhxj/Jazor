using Microsoft.CodeAnalysis;

namespace Jazor.CompilerTest;

public sealed partial class SyntaxAuditRegressionTests
{
    [TestMethod]
    [DataRow("dynamic value", "(int)value", "int", OperationKind.Conversion)]
    [DataRow("int value, dynamic delta", "value + delta", "dynamic", OperationKind.BinaryOperator)]
    [DataRow("dynamic value", "-value", "dynamic", OperationKind.UnaryOperator)]
    [DataRow("dynamic value", "value++", "dynamic", OperationKind.Increment)]
    public async Task DynamicBoundValues_IdentifyTheOperationRequiringClrBinding(
        string parameters, string expression, string resultType, OperationKind operationKind)
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile($$"""
            public static class M
            {
                public static {{resultType}} Run({{parameters}}) { return {{expression}}; }
            }
            """));

        Assert.AreEqual(operationKind, error.Kind);
        Assert.Contains("C# runtime binder", error.Message);
        Assert.AreEqual(expression, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task GenericStaticAbstractMethod_IdentifiesTheInvocation()
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile("""
            public static class M
            {
                public interface ISource<T> where T : ISource<T>
                {
                    static abstract int Read();
                }

                public static int Run<T>() where T : ISource<T> => T.Read();
            }
            """));

        Assert.AreEqual(OperationKind.Invocation, error.Kind);
        Assert.Contains("Static abstract interface dispatch", error.Message);
        Assert.AreEqual("T.Read()", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("int value, dynamic delta")]
    [DataRow("dynamic value, int delta")]
    public async Task DynamicCompoundAssignments_IdentifyTheAssignment(string parameters)
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile($$"""
            public static class M
            {
                public static void Run({{parameters}}) { value += delta; }
            }
            """));

        Assert.AreEqual(OperationKind.CompoundAssignment, error.Kind);
        Assert.Contains("C# runtime binder", error.Message);
        Assert.AreEqual("value += delta", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task ConstrainedConversion_IdentifiesTheStaticAbstractOperator()
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile("""
            public static class M
            {
                public interface IConvert<T> where T : IConvert<T>
                {
                    static abstract explicit operator int(T value);
                }

                public static int Run<T>(T value) where T : IConvert<T> => (int)value;
            }
            """));

        Assert.AreEqual(OperationKind.Conversion, error.Kind);
        Assert.Contains("requires a concrete generic runtime implementation", error.Message);
        Assert.AreEqual("(int)value", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task MarkedReadonlyStruct_RejectsValueWithoutCurrentModuleCarrier()
    {
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => Compile("""
            using ECMAScript;

            [ECMAScript]
            public readonly struct MarkedValue
            {
                public readonly int Value;
            }

            public static class M
            {
                public static MarkedValue Run(MarkedValue value) => value;
            }
            """));

        Assert.AreEqual(OperationKind.ParameterReference, error.Kind);
        Assert.Contains("require a carrier in the current generated module", error.Message);
        Assert.AreEqual("value", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }
}
