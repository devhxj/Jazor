using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Jazor.Compiler;

internal sealed class ConstrainedOperatorWitness(Compilation compilation, INamedTypeSymbol module)
{
    private readonly Dictionary<IMethodSymbol, ImmutableArray<Slot>> _slots = new(SymbolEqualityComparer.Default);

    internal readonly record struct Slot(IMethodSymbol Contract, BinaryOperatorKind Kind, string Name);

    private static IMethodSymbol? WitnessContainingMethod(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is ILocalFunctionOperation or IAnonymousFunctionOperation)
                return null;
        return operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart) as IMethodSymbol;
    }

    internal bool TryGetOperatorWitness(IBinaryOperation operation, out Slot witness)
    {
        if (operation.ConstrainedToType is ITypeParameterSymbol type &&
            operation.OperatorMethod is { } contract &&
            WitnessContainingMethod(operation) is { } method &&
            SymbolEqualityComparer.Default.Equals(type.DeclaringMethod, method.OriginalDefinition))
        {
            foreach (var slot in GetSlots(method))
            {
                if (slot.Kind == operation.OperatorKind && SymbolEqualityComparer.Default.Equals(slot.Contract, contract.OriginalDefinition))
                {
                    witness = slot;
                    return true;
                }
            }
        }
        witness = default;
        return false;
    }

    internal static bool ContainsOpenOperatorType(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => ContainsOpenOperatorType(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsOpenOperatorType) ||
            (named.ContainingType is { } containing && ContainsOpenOperatorType(containing)),
        _ => false
    };

    internal IMethodSymbol? GetForwardingCaller(IInvocationOperation operation)
        => operation.TargetMethod.TypeArguments[0] is ITypeParameterSymbol parameter &&
            WitnessContainingMethod(operation) is { } caller &&
            SymbolEqualityComparer.Default.Equals(parameter.DeclaringMethod, caller.OriginalDefinition) &&
            !GetSlots(caller).IsDefaultOrEmpty
            ? caller
            : null;

    internal const string DirectCallRequired = "Constrained generic operator helpers require a direct call. Use an explicit lambda that calls the helper with a closed type.";
    internal const string ClosedCallRequired = "Constrained generic operator calls require a closed type argument or an available forwarding witness.";

    internal ImmutableArray<Slot> GetSlots(IMethodSymbol method)
    {
        method = method.OriginalDefinition;
        if (method is not { IsStatic: true, DeclaredAccessibility: Accessibility.Private, Arity: 1, MethodKind: MethodKind.Ordinary } ||
            !SymbolEqualityComparer.Default.Equals(method.ContainingType, module) ||
            method.DeclaringSyntaxReferences.Length == 0 ||
            method.Parameters.Any(parameter => parameter.RefKind != RefKind.None || parameter.IsParams))
            return [];

        if (_slots.TryGetValue(method, out var slots))
            return slots;

        var builder = ImmutableArray.CreateBuilder<Slot>();
        // Use the declared interface contract as the slot identity. This permits forwarding
        // the same witness even when the forwarding helper never executes the operator itself.
        var parameter = method.TypeParameters[0];
        var addition = compilation.GetTypeByMetadataName("System.Numerics.IAdditionOperators`3");
        foreach (var constraint in parameter.ConstraintTypes.OfType<INamedTypeSymbol>())
        {
            if (!SymbolEqualityComparer.Default.Equals(constraint.OriginalDefinition, addition) ||
                !constraint.TypeArguments.All(type => SymbolEqualityComparer.Default.Equals(type, parameter)))
                continue;

            foreach (var contract in constraint.GetMembers().OfType<IMethodSymbol>()
                .Where(member => member.MetadataName is "op_Addition" or "op_CheckedAddition")
                .OrderBy(member => member.MetadataName, System.StringComparer.Ordinal))
            {
                builder.Add(new(contract.OriginalDefinition, BinaryOperatorKind.Add,
                    "$jazorWitness_" + contract.MetadataName));
            }
        }

        slots = builder.ToImmutable();
        _slots.Add(method, slots);
        return slots;
    }
}
