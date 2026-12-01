using Jazor.Compiler;
using Jazor.ComplierTest;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.CompilerTest;

[TestClass]
public sealed class CompilerSymbolUtilityCoverageTests
{
    [TestMethod]
    public void ObjectLiteralInitializer_RequiresBothAddParametersToBePassedByValue()
    {
        var model = Compile("""
            using System.Collections;
            public sealed record ByValue : IEnumerable
            {
                public void Add(string key, int value) { }
                public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
            }
            public sealed record ByReference : IEnumerable
            {
                public void Add(string key, in int value) { }
                public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
            }
            public static class Fixture
            {
                public static ByValue Values() => new ByValue { { "count", 1 } };
                public static ByReference References() => new ByReference { { "count", 1 } };
            }
            """);
        var values = BindExpression<IObjectCreationOperation>(model, "Values");
        var references = BindExpression<IObjectCreationOperation>(model, "References");

        Assert.IsTrue(Util.IsObjectLiteralAddInitializer(Assert.IsInstanceOfType<IInvocationOperation>(values.Initializer!.Initializers.Single())));
        Assert.IsFalse(Util.IsObjectLiteralAddInitializer(Assert.IsInstanceOfType<IInvocationOperation>(references.Initializer!.Initializers.Single())));
    }

    [TestMethod]
    public void ErasedRecordDispatch_AllowsNamedImportedHostMethodGroups()
    {
        var library = EmitReference("HostMethodGroup", """
            namespace ECMAScript
            {
                public sealed class ECMAScriptAttribute(string path) : System.Attribute;
                public sealed class ECMAScriptNameAttribute(string name) : System.Attribute;
            }
            [ECMAScript.ECMAScript("fixture")]
            public sealed record Host(int Value)
            {
                [ECMAScript.ECMAScriptName("read")]
                public int Read() => Value;
            }
            """);
        var model = Compile("public static class Fixture { public static System.Func<int> Run(Host host) => host.Read; }", library);
        var conversion = BindExpression<IMethodReferenceOperation>(model, "Run");

        Assert.IsTrue(Util.IsECMAScriptRecordProxyMember(conversion.Method));
        Assert.AreEqual("read", Util.GetConfigOrSymbolName(conversion.Method));
        Assert.IsNull(Util.GetErasedRecordInstanceMethod(conversion));
    }

    [TestMethod]
    public void ConditionalTruthLookup_RequiresStaticUnaryOperatorForTheBoundOperandType()
    {
        var model = Compile("""
            public sealed class Truth
            {
                public bool op_False(string text) => false;
                public static bool op_False(int first, int second) => false;
                public static bool operator false(Truth value) => false;
                public static bool operator true(Truth value) => true;
                public static Truth operator &(Truth left, Truth right) => right;
                public static Truth Run(Truth left, Truth right) => left && right;
            }
            """);
        var operation = BindExpression<IBinaryOperation>(model, "Run");

        var truth = Util.GetConditionalTruthOperator(operation.OperatorMethod!, isAnd: true);

        Assert.IsNotNull(truth);
        Assert.AreEqual(MethodKind.UserDefinedOperator, truth.MethodKind);
        Assert.AreEqual("op_False", truth.Name);
        Assert.IsTrue(SymbolEqualityComparer.Default.Equals(operation.LeftOperand.Type, truth.Parameters.Single().Type));
    }

    [TestMethod]
    public void ErasedRecordDispatch_DistinguishesOrdinaryNullableValuesAndAuthoredRecordMethods()
    {
        var model = Compile("""
            public interface IReader { int Read(); }
            public readonly record struct Row(int Value) : IReader
            {
                public int Read() => Value;
                public static int ReadConstant() => 3;
            }

            public struct Plain : IReader
            {
                public int Read() => 17;
            }

            public static class Fixture
            {
                public static int PlainCall(Plain? value) => ((IReader)value).Read();
                public static int GenericCall<T>(T? value) where T : struct, IReader => ((IReader)value).Read();
                public static int RecordCall(Row? value) => ((IReader)value).Read();
                public static int StaticCall() => Row.ReadConstant();
                public static int InterfaceCall(IReader value) => value.Read();
                public static int PropertyRead(Row value) => value.Value;
            }
            """);

        Assert.IsNull(Util.GetErasedRecordInstanceMethod(BindExpression<IInvocationOperation>(model, "PlainCall")));
        Assert.IsNull(Util.GetErasedRecordInstanceMethod(BindExpression<IInvocationOperation>(model, "GenericCall")));
        Assert.IsNull(Util.GetErasedRecordInstanceMethod(BindExpression<IInvocationOperation>(model, "StaticCall")));
        Assert.IsNull(Util.GetErasedRecordInstanceMethod(BindExpression<IInvocationOperation>(model, "InterfaceCall")));
        Assert.IsNull(Util.GetErasedRecordInstanceMethod(BindExpression<IPropertyReferenceOperation>(model, "PropertyRead")));

        var method = Util.GetErasedRecordInstanceMethod(BindExpression<IInvocationOperation>(model, "RecordCall"));
        Assert.IsNotNull(method);
        Assert.AreEqual("Row", method.ContainingType.Name);
        Assert.AreEqual("Read", method.Name);
    }

    [TestMethod]
    public void WhitelistNormalization_RequiresDeclaredParametersBeforeAnAccessor()
    {
        var model = Compile("public sealed class Fixture<T> { public T Value { get; } }");
        var getter = model.Compilation.GetTypeByMetadataName("Fixture`1")!.GetMembers("Value")
            .OfType<IPropertySymbol>().Single().GetMethod!;
        const string genericGetter = "Fixture<TValue>.Value.get";
        var mappings = new Dictionary<string, int>
        {
            [genericGetter] = 42
        };

        Assert.IsTrue(WhiteListLookup.TryGetValue(mappings, getter, out var matched, out var entry));
        Assert.AreEqual(genericGetter, matched);
        Assert.AreEqual(42, entry);
        Assert.IsFalse(WhiteListLookup.TryGetValue(mappings, ".get<T>", out _, out _));
    }

    [TestMethod]
    public void StructuralEquality_RequiresExactUnsealedRecordOperands()
    {
        var model = Compile("""
            public record Row(int Value);
            public sealed record Derived(int Value, int Extra) : Row(Value);
            public static class Fixture
            {
                public static bool Unknown(Row left, Row right) => left == right;
                public static bool Created() => (new Row(1)) == (new Row(1));
                public static bool Widened() => (Row)new Derived(1, 2) == new Row(1);
            }
            """);

        Assert.IsNull(StructuralRecordEquality.Bind(BindExpression<IBinaryOperation>(model, "Unknown")));
        Assert.IsNull(StructuralRecordEquality.Bind(BindExpression<IBinaryOperation>(model, "Widened")));
        var comparison = StructuralRecordEquality.Bind(BindExpression<IBinaryOperation>(model, "Created"));
        Assert.IsNotNull(comparison);
        Assert.AreEqual("Value", comparison.Fields.Single().Key);
        Assert.AreEqual(SpecialType.System_Int32, comparison.Fields.Single().Type);
    }

    private static T BindExpression<T>(SemanticModel model, string methodName) where T : class, IOperation
    {
        var expression = model.SyntaxTree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName).ExpressionBody!.Expression;
        return Assert.IsInstanceOfType<T>(model.GetOperation(expression));
    }

    private static SemanticModel Compile(string source, params MetadataReference[] references)
    {
        var tree = CSharpSyntaxTree.ParseText(source, TestMetadataReferences.PreviewParseOptions);
        var compilation = CSharpCompilation.Create("CompilerSymbolUtilities", [tree], TestMetadataReferences.Net11.AddRange(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(diagnostic => diagnostic.ToString())));
        return compilation.GetSemanticModel(tree);
    }

    private static MetadataReference EmitReference(string assemblyName, string source, params MetadataReference[] references)
    {
        var compilation = Compile(source, references).Compilation.WithAssemblyName(assemblyName);
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }
}
