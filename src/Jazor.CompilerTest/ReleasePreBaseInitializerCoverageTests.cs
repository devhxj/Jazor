using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class ReleasePreBaseInitializerCoverageTests
{
    [TestMethod]
    [DataRow("Observed = Value;", DisplayName = "Getter through an abstract intermediate class")]
    [DataRow("Value += 3;", DisplayName = "Compound assignment invokes getter")]
    [DataRow("Value++;", DisplayName = "Increment invokes getter")]
    [DataRow("var self = this; Observed = self.Value;", DisplayName = "Getter through a stable receiver alias")]
    public async Task Convert_BaseConstructorDispatchesGetter_ReportsDerivedStorageRead(string body)
    {
        var converter = Compile($$"""
            public static class Fixture
            {
                public abstract class Root
                {
                    public int Observed;
                    protected Root() { {{body}} }
                    protected abstract int Value { get; set; }
                }

                public abstract class Middle : Root
                {
                    protected override int Value { get => 0; set => Observed = value; }
                }

                public sealed class Leaf : Middle
                {
                    private int state = 47;
                    protected override int Value => state;
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);

        Assert.Contains("requires pre-base instance initialization", error.Message);
        Assert.AreEqual("= 47", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_BaseConstructorDispatchesOnlySetter_AllowsGetterWithDerivedStorage()
    {
        var converter = Compile("""
            public static class Fixture
            {
                public class Root
                {
                    private int stored;
                    public Root() { Value = 3; }
                    protected virtual int Value { get => stored; set => stored = value; }
                }
                public sealed class Leaf : Root
                {
                    private int state = 47;
                    protected override int Value => state;
                }
            }
            """);

        Assert.IsNotNull(await converter.Convert());
    }

    [TestMethod]
    [DataRow("Observed = Read();", "", DisplayName = "Derived private helper")]
    [DataRow("Observed = ((Root)this).Read();", "", DisplayName = "Identity cast of construction receiver")]
    [DataRow("var self = this; Observed = self.Read();", "", DisplayName = "Stable this alias")]
    [DataRow("var first = this; var second = first; Observed = second.Read();", "",
        DisplayName = "Transitive stable receiver aliases")]
    [DataRow("Observed = ReadThroughHelper();", "protected int ReadThroughHelper() => Read();", DisplayName = "Fixed protected helpers")]
    public async Task Convert_BaseConstructorInvokesOverrideHelper_ReportsDerivedStorageRead(
        string body, string helper)
    {
        var converter = Compile($$"""
            public static class Fixture
            {
                public class Root
                {
                    public int Observed;
                    public Root() { {{body}} }
                    {{helper}}
                    protected virtual int Read() => 0;
                }

                public sealed class Leaf : Root
                {
                    private int value = 47;
                    protected override int Read() => ReadStorage();
                    private int ReadStorage() => value;
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);

        Assert.Contains("requires pre-base instance initialization", error.Message);
        Assert.AreEqual("= 47", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    [DataRow("var receiver = new Root(false);", DisplayName = "Unrelated receiver")]
    [DataRow("var receiver = this; receiver = new Root(false);", DisplayName = "Reassigned receiver")]
    [DataRow("Root receiver; receiver = new Root(false);", DisplayName = "Receiver declared separately from assignment")]
    [DataRow("object other = new Root(false); var receiver = (Root)other;", DisplayName = "Receiver obtained by downcasting another object")]
    public async Task Convert_BaseConstructorDispatchesOnAnotherObject_AllowsDerivedInitializer(string receiver)
    {
        var converter = Compile($$"""
            public static class Fixture
            {
                public class Root
                {
                    public int Observed;
                    public Root(bool observe)
                    {
                        if (!observe)
                            return;
                        {{receiver}}
                        Observed = receiver.Read();
                    }
                    protected virtual int Read() => 5;
                }

                public sealed class Leaf : Root
                {
                    private int value = 47;
                    public Leaf() : base(true) {}
                    protected override int Read() => value;
                }
            }
            """);

        Assert.IsNotNull(await converter.Convert());
    }

    [TestMethod]
    public async Task Convert_BasePrimaryConstructorWithUnobservedStorage_AllowsIndependentDerivedInitializer()
    {
        var converter = Compile("""
            public static class Fixture
            {
                public class Root(int value)
                {
                    protected virtual int Read() => value;
                }

                public sealed class Leaf : Root
                {
                    private int storage = 47;
                    public Leaf() : base(5) {}
                    protected override int Read() => storage;
                }
            }
            """);

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.Contains("super(5)", script);
        Assert.Contains("this.#storage = $fieldInitializer0", script);
    }

    [TestMethod]
    public async Task Convert_BaseConstructorDispatchesThroughUpcast_ReportsDerivedStorageRead()
    {
        var converter = Compile("""
            public static class Fixture
            {
                public class Root
                {
                    protected internal virtual int Read() => 0;
                }

                public class Middle : Root
                {
                    public int Observed;
                    public Middle()
                    {
                        Root receiver = this;
                        Observed = receiver.Read();
                    }
                }

                public sealed class Leaf : Middle
                {
                    private int storage = 47;
                    protected internal override int Read() => storage;
                }
            }
            """);

        var error = await Assert.ThrowsExactlyAsync<SyntaxNodeTransformationException>(converter.Convert);

        Assert.Contains("requires pre-base instance initialization", error.Message);
        Assert.AreEqual("= 47", error.SourceLocation.SourceTree!.GetText().ToString(error.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_RepeatedFixedHelperWithoutVirtualDispatch_AllowsDerivedInitializer()
    {
        var converter = Compile("""
            public static class Fixture
            {
                public class Root
                {
                    public int Observed;
                    public Root()
                    {
                        Touch(2);
                        Touch(3);
                    }
                    private void Touch(int value) => Observed += value;
                    protected virtual int Read() => 0;
                }

                public sealed class Leaf : Root
                {
                    private int storage = 47;
                    protected override int Read() => storage;
                }
            }
            """);

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var script = module.ToKnRECMAScript();
        Assert.Contains("this.Touch(2)", script);
        Assert.Contains("this.Touch(3)", script);
    }

    private static AstConverter Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("PreBaseInitializer", [tree], TestMetadataReferences.Net11,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.IsEmpty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray());
        return new AstConverter(compilation.GetTypeByMetadataName("Fixture")!, compilation.GetSemanticModel(tree));
    }
}
