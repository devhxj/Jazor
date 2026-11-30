using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Jazor.Compiler;

// A fieldless handler has no per-instance state that a JavaScript reference could alias.
// Keep the ordinary struct carrier and constructor sink; only the handler's out bool
// parameter participates in the interpolation protocol.
internal static class StatelessSourceHandler
{
    internal const string AttributeName = "System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute";

    internal static bool CanLower(INamedTypeSymbol type)
    {
        if (type is not { TypeKind: TypeKind.Struct, IsRecord: false, IsGenericType: false, IsRefLikeType: false } ||
            !Util.HasAttribute(type, AttributeName) || !type.AllInterfaces.IsEmpty)
            return false;

        var constructors = type.InstanceConstructors.Where(static constructor => !constructor.IsImplicitlyDeclared).ToArray();
        if (constructors.Length != 1)
            return false;

        var constructor = constructors[0];
        return constructor.DeclaringSyntaxReferences.All(static reference =>
                reference.GetSyntax() is ConstructorDeclarationSyntax { Initializer: null }) &&
            constructor.Parameters.All(parameter => !parameter.IsParams &&
                (parameter.RefKind == RefKind.None ||
                 parameter.RefKind == RefKind.Out &&
                 parameter.Type.SpecialType == SpecialType.System_Boolean &&
                 parameter.Ordinal == constructor.Parameters.Length - 1)) &&
            type.GetMembers().All(static member => member switch
            {
                IMethodSymbol { MethodKind: MethodKind.Constructor } => true,
                IMethodSymbol { MethodKind: MethodKind.Ordinary } method =>
                    !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                    method.Parameters.All(static parameter => parameter.RefKind == RefKind.None),
                IFieldSymbol { IsConst: true } => true,
                _ => false
            });
    }
}
