using Microsoft.CodeAnalysis;
using Jazor.Common;

namespace Jazor.Compiler;

internal static class SourceExtensionMember
{
    public static IEnumerable<IMethodSymbol> GetMethods(INamedTypeSymbol block)
    {
        foreach (var member in block.GetMembers())
        {
            switch (member)
            {
                // Roslyn also lists accessors directly in GetMembers. Enumerate them
                // through the property so a helper body is emitted only once.
                case IMethodSymbol { AssociatedExtensionImplementation: not null, AssociatedSymbol: not IPropertySymbol } method:
                    yield return method;
                    break;
                case IPropertySymbol property:
                    if (property.GetMethod is { } getter)
                        yield return getter;
                    if (property.SetMethod is { } setter)
                        yield return setter;
                    break;
            }
        }
    }

    public static bool IsInstanceExtension(IMethodSymbol method)
        => method.IsExtensionMethod || !method.IsStatic && method.ContainingType.IsExtension;

    public static IMethodSymbol? GetAuthoredMethod(IMethodSymbol method)
    {
        if (method.ContainingType.IsExtension)
            return method;
        if (!method.IsImplicitlyDeclared)
            return null;

        // Explicit calls through the enclosing C# type bind the generated static
        // implementation. Match its symbol to the same helper used by instance syntax.
        var original = method.OriginalDefinition;
        foreach (var block in method.ContainingType.GetTypeMembers().Where(static type => type.IsExtension))
            foreach (var candidate in GetMethods(block))
                if (SymbolEqualityComparer.Default.Equals(candidate.AssociatedExtensionImplementation?.OriginalDefinition, original))
                    return candidate;
        return null;
    }

    public static string GetHelperName(IMethodSymbol method)
        => "$extension_" + Format.HashName(method.OriginalDefinition.ToDisplayString(Format.NameFormat));
}
