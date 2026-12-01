using Jazor.Compiler;

namespace Jazor.ComplierTest;

public sealed partial class ReleaseConstructorCoverageTests
{
    [TestMethod]
    public async Task Convert_ExplicitObjectBaseInitializer_ReportsAuthoredInitializer()
    {
        var converter = CreateConverter("""
            public static class TestModule
            {
                public sealed class Probe
                {
                    public Probe() : base() { }
                }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);
        Assert.Contains("explicit initializer for the external base constructor", failure.Message);
        Assert.AreEqual(": base()", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("public static async System.Threading.Tasks.Task<int> Run() { await System.Threading.Tasks.Task.Yield(); return 1; }")]
    [DataRow("public static System.Collections.Generic.IEnumerable<int> Run() { yield return 1; }")]
    public async Task Convert_ModuleStaticConstructorWithSuspendingMember_ReportsStaticConstructor(string member)
    {
        var converter = CreateConverter($$"""
            public static class TestModule
            {
                static TestModule() { }
                {{member}}
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);
        Assert.Contains("module class does not support static constructor", failure.Message);
        Assert.AreEqual("TestModule", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }
    [TestMethod]
    [DataRow("public static async System.Threading.Tasks.Task<int> Run() { await System.Threading.Tasks.Task.Yield(); return 1; }")]
    [DataRow("public static System.Collections.Generic.IEnumerable<int> Run() { yield return 1; }")]
    public async Task Convert_MemberStaticConstructorWithSuspendingMethod_ReportsStaticConstructor(string member)
    {
        var converter = CreateConverter($$"""
            public static class TestModule
            {
                public sealed class Probe
                {
                    static Probe() { }
                    {{member}}
                }
            }
            """, out _);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);
        Assert.Contains("member class does not support static constructor", failure.Message);
        Assert.AreEqual("Probe", failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }
}
