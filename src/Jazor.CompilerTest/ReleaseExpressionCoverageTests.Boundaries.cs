using Jazor.Compiler;

namespace Jazor.CompilerTest;

public sealed partial class ReleaseExpressionCoverageTests
{
    [TestMethod]
    [DataRow("+= amount")]
    [DataRow("-= amount")]
    public async Task DynamicRightOperandOfCompoundAssignment_ReportsBinderBoundary(string update)
    {
        var compilation = Compile($$"""
            public static class Subject
            {
                public static int Run(int value, dynamic amount)
                {
                    value {{update}};
                    return value;
                }
            }
            """);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => ConvertAsync(compilation));
        StringAssert.Contains(error.Message, "requires the C# runtime binder");
    }

    [TestMethod]
    [DataRow("IUnaryNegationOperators<T,T>", "return -value;", "-value")]
    [DataRow("IIncrementOperators<T>", "return ++value;", "++value")]
    [DataRow("IAdditionOperators<T,T,T>", "value += value; return value;", "value += value")]
    public async Task OpenGenericOperators_DiagnoseTheBoundOperation(string constraint, string body, string operation)
    {
        var compilation = Compile($$"""
            using System.Numerics;

            public static class Subject
            {
                public static T Run<T>(T value) where T : {{constraint}}
                {
                    {{body}}
                }
            }
            """);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => ConvertAsync(compilation));
        StringAssert.Contains(error.Message, "requires a concrete generic runtime implementation");
        Assert.AreEqual(operation, error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task PropertyPathWithExplicitlyDisabledIndexing_RejectsArrayAccessAtSelector()
    {
        var compilation = Compile("""
            using System;
            using ECMAScript;

            [ECMAScript]
            public static class Host
            {
                [ECMAScriptInline("__arg2")]
                public static extern string Path<T, TValue>(T source,
                    [ECMAScriptPropertyPath(ArrayIndices = false)] Func<T, TValue> path);
            }

            public static class Subject
            {
                public sealed record Row(string[] Labels);
                public static string Run(Row row) => Host.Path(row, value => value.Labels[0]);
            }
            """);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => ConvertAsync(compilation));
        StringAssert.Contains(error.Message, "does not support indexed paths");
        Assert.AreEqual("value => value.Labels[0]", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task HandlerReceiverInConditionalAccess_ReportsAuthoredInterpolation()
    {
        var compilation = Compile("""
            using System.Runtime.CompilerServices;

            public static class Subject
            {
                public sealed class Receiver
                {
                    public void Write([InterpolatedStringHandlerArgument("")] Handler handler) { }
                }

                [InterpolatedStringHandler]
                public sealed class Handler
                {
                    public Handler(int literalLength, int formattedCount, Receiver receiver) { }
                    public void AppendLiteral(string value) { }
                }

                public static void Run(Receiver receiver) => receiver?.Write($"hello");
            }
            """);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => ConvertAsync(compilation));
        StringAssert.Contains(error.Message, "cannot supply a handler receiver dependency");
        Assert.AreEqual("$\"hello\"", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task HandlerPassedByIn_ReportsAuthoredInterpolation()
    {
        var compilation = Compile("""
            using System.Runtime.CompilerServices;

            public static class Subject
            {
                [InterpolatedStringHandler]
                public sealed class Handler
                {
                    public Handler(int literalLength, int formattedCount) { }
                    public void AppendLiteral(string value) { }
                }

                private static void Write(in Handler handler) { }
                public static void Run() => Write($"hello");
            }
            """);
        var error = await Assert.ThrowsExactlyAsync<OperationTransformationException>(() => ConvertAsync(compilation));
        StringAssert.Contains(error.Message, "must pass the handler by value");
        Assert.AreEqual("$\"hello\"", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }
}
