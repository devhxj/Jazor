using Acornima;
using Jazor.Common;
using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class RuntimeClassOverrideNameScenarioTests
{
    [TestMethod]
    public async Task Convert_AbstractOverride_UsesBaseNamesAcrossDifferentOverloadSets()
    {
        var (module, semanticModel) = CompileModule(
            """
            using ECMAScript;

            public static class TestModule
            {
                public abstract class Base
                {
                    public abstract int Read();
                    public int Read(int value) => value;
                    [ECMAScriptName("current")]
                    public abstract int Value { get; set; }
                }

                public class Derived : Base
                {
                    public override int Read() => 1;
                    public override int Value { get; set; }
                }

                public static int ReadBase(Base item) => item.Read();
                public static int ReadDerived(Derived item) => item.Read();
                public static int ReadValue(Derived item) => item.Value;
                public static void WriteValue(Base item) => item.Value = 3;
            }
            """);
        var baseMethod = module.GetTypeMembers("Base").Single().GetMembers("Read")
            .OfType<IMethodSymbol>().Single(static method => method.Parameters.IsEmpty);
        var slot = "Read" + Format.HashName(baseMethod.ToDisplayString(Format.NameFormat));

        var result = await new AstConverter(module, semanticModel).Convert();

        Assert.IsNotNull(result);
        var script = result.ToKnRECMAScript();
        StringAssert.Contains(script, $"{slot}() {{", StringComparison.Ordinal);
        StringAssert.Contains(script, "function ReadBase(item) {", StringComparison.Ordinal);
        StringAssert.Contains(script, "function ReadDerived(item) {", StringComparison.Ordinal);
        Assert.HasCount(3, script.Split($"return item.{slot}();", StringSplitOptions.None));
        StringAssert.Contains(script, "get current()", StringComparison.Ordinal);
        StringAssert.Contains(script, "set current(value)", StringComparison.Ordinal);
        StringAssert.Contains(script, "return item.current;", StringComparison.Ordinal);
        StringAssert.Contains(script, "item.current = 3;", StringComparison.Ordinal);
        _ = new Parser().ParseModule(script);
    }

    [TestMethod]
    public void GetConfigOrSymbolName_DerivedOverload_DoesNotShadowBareBaseName()
    {
        var (module, _) = CompileModule(
            """
            public static class TestModule
            {
                public class Base
                {
                    public virtual int Read() => 1;
                }

                public class Derived : Base
                {
                    public int Read(int value) => value;
                }
            }
            """);
        var baseMethod = module.GetTypeMembers("Base").Single().GetMembers("Read").OfType<IMethodSymbol>().Single();
        var derivedMethod = module.GetTypeMembers("Derived").Single().GetMembers("Read").OfType<IMethodSymbol>().Single();

        Assert.AreEqual("Read", Util.GetConfigOrSymbolName(baseMethod));
        Assert.AreEqual(
            "Read" + Format.HashName(derivedMethod.ToDisplayString(Format.NameFormat)),
            Util.GetConfigOrSymbolName(derivedMethod));
    }

    [TestMethod]
    public void GetMemberIndexerAccessorHelperName_OverrideKeepsDistinctBaseGetterAndSetterSlots()
    {
        var (module, _) = CompileModule(
            """
            public static class TestModule
            {
                public abstract class Base
                {
                    public abstract int this[int index] { get; set; }
                }

                public abstract class Derived : Base
                {
                    public abstract override int this[int index] { get; set; }
                }
            }
            """);
        var baseIndexer = module.GetTypeMembers("Base").Single().GetMembers().OfType<IPropertySymbol>().Single();
        var derivedIndexer = module.GetTypeMembers("Derived").Single().GetMembers().OfType<IPropertySymbol>().Single();
        var getter = Util.GetMemberIndexerAccessorHelperName(baseIndexer.GetMethod!);
        var setter = Util.GetMemberIndexerAccessorHelperName(baseIndexer.SetMethod!);

        Assert.AreEqual(getter, Util.GetMemberIndexerAccessorHelperName(derivedIndexer.GetMethod!));
        Assert.AreEqual(setter, Util.GetMemberIndexerAccessorHelperName(derivedIndexer.SetMethod!));
        Assert.AreNotEqual(getter, setter);
    }

    [TestMethod]
    public void ConvertRuntimeClass_OverrideWithConflictingAlias_IdentifiesDerivedDeclarationAndBaseSlot()
    {
        var (module, semanticModel) = CompileModule(
            """
            using ECMAScript;

            public static class TestModule
            {
                public abstract class Base
                {
                    [ECMAScriptName("baseValue")]
                    public abstract int Value { get; }
                }

                public class Derived : Base
                {
                    [ECMAScriptName("derivedValue")]
                    public override int Value => 1;
                }
            }
            """);
        var derived = module.GetTypeMembers("Derived").Single();

        var error = Assert.ThrowsExactly<SymbolTransformationException>(
            () => new AstConverter(module, semanticModel).ConvertRuntimeClass(derived));

        Assert.AreEqual(SymbolKind.Property, error.Kind);
        Assert.AreEqual(derived.GetMembers("Value").OfType<IPropertySymbol>().Single().Locations.Single(), error.SourceLocation);
        StringAssert.Contains(error.Message, "Derived.Value", StringComparison.Ordinal);
        StringAssert.Contains(error.Message, "'derivedValue' but must use dispatch slot 'baseValue'", StringComparison.Ordinal);
    }

    [TestMethod]
    public void ConvertRuntimeClass_AliasOverInheritedAbstractMethod_ReportsTheShadowingMember()
    {
        var (module, model) = CompileModule("""
            using ECMAScript;
            public static class TestModule
            {
                public abstract class Base { public abstract int Read(); }
                public abstract class Middle : Base
                {
                    [ECMAScriptName("Read")]
                    public int Other => 9;
                }
            }
            """);
        var middle = module.GetTypeMembers("Middle").Single();
        var error = Assert.ThrowsExactly<SymbolTransformationException>(() => new AstConverter(module, model).ConvertRuntimeClass(middle));
        Assert.AreEqual(middle.GetMembers("Other").Single().Locations[0], error.SourceLocation);
        Assert.Contains("duplicate JavaScript member name 'Read'", error.Message);
    }

    private static (INamedTypeSymbol Module, SemanticModel SemanticModel) CompileModule(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(
            source, TestMetadataReferences.PreviewParseOptions, path: "RuntimeClassOverrideNameScenario.cs");
        var compilation = CSharpCompilation.Create(
            "RuntimeClassOverrideNameScenario",
            [tree],
            TestMetadataReferences.Net11.Add(MetadataReference.CreateFromFile(typeof(ECMAScript.ECMAScriptNameAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(static diagnostic => diagnostic.ToString())));
        var model = compilation.GetSemanticModel(tree);
        return (compilation.GlobalNamespace.GetTypeMembers("TestModule").Single(), model);
    }
}
