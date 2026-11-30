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

    internal ImmutableArray<Slot> GetSlots(IMethodSymbol method)
    {
        method = method.OriginalDefinition;
        if (method is not { IsStatic: true, DeclaredAccessibility: Accessibility.Private, Arity: 1, MethodKind: MethodKind.Ordinary } ||
            !SymbolEqualityComparer.Default.Equals(method.ContainingType, module) ||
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
