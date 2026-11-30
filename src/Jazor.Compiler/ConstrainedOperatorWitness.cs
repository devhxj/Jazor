using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Jazor.Compiler;

internal sealed class ConstrainedOperatorWitness(Compilation compilation, INamedTypeSymbol module)
{
    private readonly ConcurrentDictionary<IMethodSymbol, ImmutableArray<Slot>> _slots = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IMethodSymbol, Usage> _usage = new(SymbolEqualityComparer.Default);

    private readonly INamedTypeSymbol? _additionContract = compilation.GetTypeByMetadataName("System.Numerics.IAdditionOperators`3");

    private sealed record Usage(HashSet<IMethodSymbol> Contracts, HashSet<IMethodSymbol> ForwardedMethods);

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
            IsEligible(caller)
            ? caller
            : null;

    internal const string DirectCallRequired = "Constrained generic operator helpers require a direct call. Use an explicit lambda that calls the helper with a closed type.";
    internal const string ClosedCallRequired = "Constrained generic operator calls require a closed type argument or an available forwarding witness.";

    internal ImmutableArray<Slot> GetSlots(IMethodSymbol method)
    {
        method = method.OriginalDefinition;
        if (!IsEligible(method))
            return [];

        if (_slots.TryGetValue(method, out var slots))
            return slots;

        var contracts = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { method };
        var pending = new Queue<IMethodSymbol>();
        pending.Enqueue(method);
        while (pending.Count != 0)
        {
            var current = pending.Dequeue();
            var usage = GetUsage(current);
            contracts.UnionWith(usage.Contracts);
            // Follow only calls that pass the same open T. A closed call supplies its
            // own implementation. Visit each helper once, including recursive cycles.
            foreach (var target in usage.ForwardedMethods)
                if (visited.Add(target))
                    pending.Enqueue(target);
        }

        slots = contracts.OrderBy(contract => contract.MetadataName, System.StringComparer.Ordinal)
            .Select(contract => new Slot(contract, BinaryOperatorKind.Add, "$jazorWitness_" + contract.MetadataName))
            .ToImmutableArray();
        _slots.TryAdd(method, slots);
        return slots;
    }

    private bool IsEligible(IMethodSymbol method)
    {
        method = method.OriginalDefinition;
        if (method is not { IsStatic: true, DeclaredAccessibility: Accessibility.Private, Arity: 1, MethodKind: MethodKind.Ordinary } ||
            !SymbolEqualityComparer.Default.Equals(method.ContainingType, module) ||
            method.DeclaringSyntaxReferences.Length == 0 ||
            method.Parameters.Any(parameter => parameter.RefKind != RefKind.None || parameter.IsParams))
            return false;

        var parameter = method.TypeParameters[0];
        return parameter.ConstraintTypes.OfType<INamedTypeSymbol>().Any(constraint =>
            SymbolEqualityComparer.Default.Equals(constraint.OriginalDefinition, _additionContract) &&
            constraint.TypeArguments.All(type => SymbolEqualityComparer.Default.Equals(type, parameter)));
    }

    private Usage GetUsage(IMethodSymbol method)
    {
        if (_usage.TryGetValue(method, out var usage))
            return usage;

        var contracts = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var forwardedMethods = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var implementation = method.PartialImplementationPart ?? method;
        var parameter = implementation.TypeParameters[0];
        foreach (var reference in implementation.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not MethodDeclarationSyntax declaration ||
                (declaration.Body as SyntaxNode ?? declaration.ExpressionBody) is not { } body ||
                compilation.GetSemanticModel(body.SyntaxTree).GetOperation(body) is not { } operation)
                continue;

            foreach (var candidate in OperationTree.EnumerateInFunction(operation))
            {
                if (candidate is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: { } contract } binary &&
                    SymbolEqualityComparer.Default.Equals(binary.ConstrainedToType, parameter) &&
                    SymbolEqualityComparer.Default.Equals(contract.ContainingType.OriginalDefinition, _additionContract) &&
                    contract.MetadataName is "op_Addition" or "op_CheckedAddition")
                    contracts.Add(contract.OriginalDefinition);

                if (candidate is IInvocationOperation { TargetMethod.Arity: 1 } call &&
                    SymbolEqualityComparer.Default.Equals(call.TargetMethod.TypeArguments[0], parameter) &&
                    IsEligible(call.TargetMethod))
                    forwardedMethods.Add(call.TargetMethod.OriginalDefinition);
            }
        }

        usage = new(contracts, forwardedMethods);
        _usage.TryAdd(method, usage);
        return usage;
    }
}
