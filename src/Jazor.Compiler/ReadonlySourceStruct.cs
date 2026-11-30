using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Jazor.Compiler;

internal static class ReadonlySourceStruct
{
    // Scalar, get-only state cannot distinguish a by-value copy from an alias. Initializers
    // and per-closed-type storage need more than the constructor/default call protocol below.
    public static bool NeedsZeroSelector(INamedTypeSymbol type)
        => type.InstanceConstructors.Any(static constructor => !constructor.IsImplicitlyDeclared);

    public static bool HasMutableFields(INamedTypeSymbol type)
        => type.GetMembers().OfType<IFieldSymbol>().Any(static field => !field.IsReadOnly && !field.IsStatic);

    public static bool CanLower(INamedTypeSymbol type)
        => StatelessSourceHandler.CanLower(type) ||
            type is { TypeKind: TypeKind.Struct, IsRecord: false, IsGenericType: false } &&
            // Interpolated handlers require the separate stateless protocol above.
            !Util.HasAttribute(type, StatelessSourceHandler.AttributeName) &&
            type.AllInterfaces.IsEmpty &&
            // Fields-only mutable layouts support construction and reads. Instance methods
            // could expose mutations that require independent copies at storage boundaries.
            (!HasMutableFields(type) || type.GetMembers().All(static member =>
                member is IFieldSymbol { IsImplicitlyDeclared: false, DeclaredAccessibility: Accessibility.Public or Accessibility.Internal } or
                    IMethodSymbol { MethodKind: MethodKind.Constructor })) &&
            type.InstanceConstructors.Count(static constructor => !constructor.IsImplicitlyDeclared) <= 1 &&
            type.InstanceConstructors.Where(static constructor => !constructor.IsImplicitlyDeclared).All(static constructor =>
                constructor.DeclaringSyntaxReferences.All(reference =>
                    reference.GetSyntax() is ConstructorDeclarationSyntax { Initializer: null }) &&
                constructor.Parameters.All(static parameter => parameter.RefKind == RefKind.None && !parameter.IsParams)) &&
            type.GetMembers().All(static member => member switch
            {
                IFieldSymbol field => field.IsConst ||
                    !field.IsStatic && field.RefKind == RefKind.None && IsScalar(field.Type) &&
                    field.DeclaringSyntaxReferences.All(reference =>
                        reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: null }),
                IPropertySymbol property => !property.IsIndexer && property.SetMethod is null && property.RefKind == RefKind.None &&
                    property.DeclaringSyntaxReferences.All(reference =>
                        reference.GetSyntax() is PropertyDeclarationSyntax { Initializer: null }),
                IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.PropertyGet or MethodKind.Ordinary } method =>
                    !method.ReturnsByRef && !method.ReturnsByRefReadonly,
                _ => false
            });

    private static bool IsScalar(ITypeSymbol type)
        => type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or
            SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_String;
}
