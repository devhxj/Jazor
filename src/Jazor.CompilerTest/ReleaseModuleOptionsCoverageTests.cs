using Acornima;
using Acornima.Ast;
using Jazor.Compiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.ComplierTest;

[TestClass]
public sealed class ReleaseModuleOptionsCoverageTests
{
    [TestMethod]
    public async Task Convert_HostNamedExplicitInterfaceMethod_ProjectsFieldReference()
    {
        const string source = """
            public interface ILifecycle
            {
                int Read();
            }

            public sealed class TestModule : ILifecycle
            {
                private int state;
                int ILifecycle.Read() => state + 1;
            }
            """;
        var (type, model) = CreateModule(source);
        var interfaceMethod = type.GetMembers().OfType<IMethodSymbol>()
            .Single(method => !method.ExplicitInterfaceImplementations.IsEmpty);
        var names = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default)
        {
            [interfaceMethod] = "readState"
        };
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            Host = new StateProjectionHost(),
            DeclaredNames = names,
            MemberFilter = member => SymbolEqualityComparer.Default.Equals(member, interfaceMethod)
        });

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        Assert.Contains("function readState()", text);
        Assert.Contains("return hostState + 1", text);
    }

    [TestMethod]
    public async Task Convert_HostModuleWithStaticConstructor_ReportsAuthoredTypeName()
    {
        var (type, model) = CreateModule("""
            public static class TestModule
            {
                private static int state;
                static TestModule() { state = 5; }
                public static int Read() => state;
            }
            """);
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            Host = new StateProjectionHost()
        });

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(converter.Convert);

        Assert.Contains("module class does not support static constructor", failure.Message);
        Assert.AreEqual("TestModule",
            failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_RuntimeFilterExcludesBaseSetter_DerivedGetterDoesNotForwardIt()
    {
        var (type, model) = CreateModule("""
            public static class TestModule
            {
                public class Base
                {
                    public virtual int Value { get => 1; set { } }
                }

                public sealed class Leaf : Base
                {
                    public override int Value => 7;
                }
            }
            """);
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            RuntimeMemberFilter = static member => member is not IMethodSymbol { MethodKind: MethodKind.PropertySet }
        });

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        Assert.Contains("class Leaf extends Base", text);
        Assert.Contains("return 7", text);
        Assert.DoesNotContain("set Value(", text);
        Assert.DoesNotContain("super.Value = ", text);
    }

    [TestMethod]
    public async Task Convert_HostNamesReserveSourceHelperBinding_UsesDistinctNameInModule()
    {
        var (type, model) = CreateModule("""
            public static class TestModule
            {
                public static int Read() => new Helper().Value;
            }

            internal sealed class Helper
            {
                private int seed = 13;
                public int Value => seed;
            }
            """);
        var read = type.GetMembers("Read").Single();
        var helper = model.Compilation.GetTypeByMetadataName("Helper")!;
        var names = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default)
        {
            [read] = "Helper"
        };
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            Host = new StateProjectionHost(),
            DeclaredNames = names,
            MemberFilter = member => SymbolEqualityComparer.Default.Equals(member, read)
        });

        var actualName = converter.DeclaredNames[helper];
        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        Assert.AreEqual("Helper", converter.DeclaredNames[read]);
        Assert.StartsWith("m$", actualName);
        Assert.Contains($"class {actualName}", text);
        Assert.Contains($"return (new {actualName}).Value", text);
        Assert.Contains("export { Helper as Read }", text);
        Assert.Contains("return this.#seed", text);
    }

    [TestMethod]
    public async Task Convert_InheritedMetadataModuleFiltersToSourceMembers_ProjectsInheritedState()
    {
        var baseTree = CSharpSyntaxTree.ParseText("""
            public abstract class MetadataBase
            {
                protected int state;
            }
            """);
        var baseCompilation = CSharpCompilation.Create("ModuleOptionsBase", [baseTree],
            TestMetadataReferences.Net11, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = baseCompilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var (type, model) = CreateModule("""
            public sealed class TestModule : MetadataBase
            {
                public int Read() => state + 1;
            }
            """, MetadataReference.CreateFromImage(image.ToArray()));
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            Host = new StateProjectionHost(),
            ModulePolicy = InheritedModuleProjectionPolicy.Instance,
            MemberFilter = static member => member.Locations.Any(location => location.IsInSource)
        });

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        Assert.Contains("return hostState + 1", text);
        Assert.DoesNotContain("let state", text);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("public Probe(bool other) { }")]
    public async Task Convert_FilteredConstructorTarget_ReportsChainedInitializer(string otherConstructor)
    {
        var (type, model) = CreateModule($$"""
            public static class TestModule
            {
                public sealed class Probe
                {
                    public Probe() : this(5) { }
                    private Probe(int value) { }
                    {{otherConstructor}}
                }
            }
            """);
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            RuntimeMemberFilter = static member => member is not IMethodSymbol
                { MethodKind: MethodKind.Constructor, DeclaredAccessibility: Accessibility.Private }
        });

        var failure = await Assert.ThrowsExactlyAsync<OperationTransformationException>(converter.Convert);

        Assert.Contains("chained constructor is excluded from the runtime class", failure.Message);
        Assert.AreEqual(": this(5)",
            failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_FilteredEvent_LeavesExportWithSameNameAvailable()
    {
        var (type, model) = CreateModule("""
            using System;
            using System.ComponentModel;

            public static class TestModule
            {
                public static event Action Ready;
                [Description("@#add_Ready")]
                public static int Read() => 5;
            }
            """);
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            MemberFilter = static member => member is not IEventSymbol
        });

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        Assert.Contains("function add_Ready()", text);
        Assert.DoesNotContain("$event", text);
    }

    [TestMethod]
    public async Task Convert_InstanceModuleEvent_ReportsAuthoredEvent()
    {
        var (type, model) = CreateModule("""
            public sealed class TestModule
            {
                public event System.Action Changed;
            }
            """);

        var failure = await Assert.ThrowsExactlyAsync<SymbolTransformationException>(
            new AstConverter(type, model).Convert);

        Assert.Contains("module event 'Changed' must be static", failure.Message);
        Assert.AreEqual("Changed",
            failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    [TestMethod]
    public async Task Convert_DerivedConstructorsWithStaticInitialization_GuardBeforeSuper()
    {
        var (type, model) = CreateModule("""
            public static class TestModule
            {
                public class Base
                {
                    public Base(int value) { }
                }

                public sealed class Single : Base
                {
                    static Single() { }
                    public Single() : base(1) { }
                }

                public sealed class Overloaded : Base
                {
                    static Overloaded() { }
                    public Overloaded() : base(2) { }
                    public Overloaded(int value) : base(value) { }
                }
            }
            """);

        var module = await new AstConverter(type, model).Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        StringAssert.Matches(text, new System.Text.RegularExpressions.Regex(@"constructor\(\)\s*\{\s*Single\.\$initializeType\(\);\s*super\(1\);"));
        StringAssert.Matches(text, new System.Text.RegularExpressions.Regex(@"constructor\(\)\s*\{\s*Overloaded\.\$initializeType\(\);\s*let \$args = arguments;"));
    }

    [TestMethod]
    public async Task Convert_FilteredDeepNestedClass_EmitsOnlySelectedRuntimeClasses()
    {
        var (type, model) = CreateModule("""
            public static class TestModule
            {
                public class Container
                {
                    public sealed class Ignored { }
                    public sealed class Included { }
                }
            }
            """);
        var converter = new AstConverter(type, model, AstConverterOptions.Default with
        {
            MemberFilter = static member => member.Name != "Ignored"
        });

        var module = await converter.Convert();
        Assert.IsNotNull(module);
        var text = module.ToKnRECMAScript();

        Assert.Contains("class Container", text);
        Assert.Contains("class Included", text);
        Assert.DoesNotContain("class Ignored", text);
    }

    [TestMethod]
    public void ConvertRuntimeClass_UnownedReadonlyStruct_ReportsAuthoredDeclaration()
    {
        var (type, model) = CreateModule("""
            public static class TestModule { }
            public readonly struct Unowned
            {
                public readonly int Value;
                public Unowned(int value) => Value = value;
            }
            """);
        var unowned = model.Compilation.GetTypeByMetadataName("Unowned")!;
        var converter = new AstConverter(type, model);

        var failure = Assert.ThrowsExactly<SymbolTransformationException>(
            () => converter.ConvertRuntimeClass(unowned));

        Assert.Contains("requires value copies and zero initialization", failure.Message);
        Assert.AreEqual("Unowned",
            failure.SourceLocation.SourceTree!.GetText().ToString(failure.SourceLocation.SourceSpan));
    }

    private static (INamedTypeSymbol Type, SemanticModel Model) CreateModule(
        string source, MetadataReference? baseReference = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions, path: "ModuleOptions.cs");
        var compilation = CSharpCompilation.Create(
            "ModuleOptions",
            [tree],
            baseReference is null ? TestMetadataReferences.Net11 : TestMetadataReferences.Net11.Add(baseReference),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.HasCount(0, errors, string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return (compilation.GetTypeByMetadataName("TestModule")!, compilation.GetSemanticModel(tree));
    }

    private sealed class StateProjectionHost : SemanticWalkerHost
    {
        public override Expression? RewriteFieldReference(
            IFieldReferenceOperation operation, SenseArgument argument, Expression? instance)
            => operation.Field.Name == "state" ? new Identifier("hostState") : null;
    }
}
