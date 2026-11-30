using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

internal static class StructuralRecordEquality
{
    internal sealed record Field(string Key, SpecialType Type, Field[]? Children);
    internal sealed record Comparison(IOperation Left, IOperation Right, Field[] Fields, bool InstanceCall, bool Negated);

    public static bool IsCandidate(IMethodSymbol? method)
        => method is { ContainingType.IsRecord: true } &&
            (method.Name is "op_Equality" or "op_Inequality" ||
             method is { Name: "Equals", IsStatic: false, Parameters.Length: 1 } &&
             SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.ContainingType));

    public static Comparison? Bind(IOperation operation)
    {
        var (method, left, right, negated) = operation switch
        {
            IBinaryOperation binary => (binary.OperatorMethod, binary.LeftOperand, binary.RightOperand,
                binary.OperatorKind == BinaryOperatorKind.NotEquals),
            IInvocationOperation { Instance: { } receiver, Arguments.Length: 1 } invocation =>
                (invocation.TargetMethod, receiver, invocation.Arguments[0].Value, false),
            _ => (null, null, null, false)
        };

        if (!IsCandidate(method) || method is not { IsImplicitlyDeclared: true } ||
            !IsExact(left!, method.ContainingType) || !IsExact(right!, method.ContainingType) ||
            BindFields(method.ContainingType, new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default)) is not { } fields)
            return null;

        return new Comparison(left!, right!, fields, operation is IInvocationOperation, negated);
    }

    private static Field[]? BindFields(INamedTypeSymbol record, HashSet<INamedTypeSymbol> ancestors)
    {
        if (record is not { TypeKind: TypeKind.Class, IsGenericType: false, BaseType.SpecialType: SpecialType.System_Object } ||
            record.DeclaringSyntaxReferences.Length != 1 ||
            record.DeclaringSyntaxReferences[0].GetSyntax() is not RecordDeclarationSyntax { ParameterList: { } positional } ||
            Util.IsExternalECMAScriptImport(record) || !ancestors.Add(record))
            return null;

        // Even the synthesized equality operator delegates to Equals(R). Custom
        // equality, or storage without a positional JS key, changes this contract.
        if (record.GetMembers("Equals").OfType<IMethodSymbol>().Any(method => !method.IsImplicitlyDeclared) ||
            record.GetMembers("EqualityContract").Any(member => !member.IsImplicitlyDeclared) ||
            record.InstanceConstructors.Any(constructor => constructor.DeclaringSyntaxReferences.Any(
                syntax => syntax.GetSyntax() is ConstructorDeclarationSyntax)))
            return null;
        var fields = record.GetMembers().OfType<IFieldSymbol>().Where(static field => !field.IsStatic).ToArray();
        if (fields.Length != positional.Parameters.Count || fields.Length == 0)
            return null;

        var comparedFields = new Field[fields.Length];
        var usedKeys = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < fields.Length; index++)
        {
            var parameter = positional.Parameters[index];
            if (parameter.Default is not null ||
                record.GetMembers(parameter.Identifier.ValueText).OfType<IPropertySymbol>().SingleOrDefault() is not { } property ||
                !property.DeclaringSyntaxReferences.Any(propertyReference => propertyReference.GetSyntax() is ParameterSyntax) ||
                property.GetAttributes().Length != 0 ||
                !fields.Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property)))
                return null;

            var key = Util.GetConfigOrSymbolName(property);
            // An omitted null string has no own JS key. Exclude Object.prototype
            // slots so a missing value cannot read something other than undefined.
            if (key is "__proto__" or "constructor" or "toString" or "toLocaleString" or "valueOf" or
                "hasOwnProperty" or "isPrototypeOf" or "propertyIsEnumerable" or "__defineGetter__" or
                "__defineSetter__" or "__lookupGetter__" or "__lookupSetter__" || !usedKeys.Add(key))
                return null;

            // Sealing proves that a nested slot cannot contain derived record state.
            Field[]? children = null;
            if (!IsScalar(property.Type) &&
                (property.Type is not INamedTypeSymbol { IsRecord: true, IsSealed: true } nested ||
                 (children = BindFields(nested, ancestors)) is null))
                return null;

            comparedFields[index] = new Field(key, property.Type.SpecialType, children);
        }

        ancestors.Remove(record);
        return comparedFields;
    }

    private static bool IsExact(IOperation operand, INamedTypeSymbol record)
    {
        if (operand.ConstantValue is { HasValue: true, Value: null })
            return true;
        if (!SymbolEqualityComparer.Default.Equals(operand.Type, record))
            return false;
        while (operand is IParenthesizedOperation parenthesized)
            operand = parenthesized.Operand;
        return record.IsSealed || operand is IObjectCreationOperation;
    }

    private static bool IsScalar(ITypeSymbol type)
        => type.TypeKind == TypeKind.Enum || type.SpecialType is
            SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or
            SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_Single or SpecialType.System_Double;
}
