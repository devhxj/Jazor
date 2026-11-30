using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Jazor.Compiler;

internal sealed class GenericRuntimeWitness(Compilation compilation, INamedTypeSymbol module)
{
    private readonly ConcurrentDictionary<IMethodSymbol, Requirements> _requirements = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IMethodSymbol, Usage> _usage = new(SymbolEqualityComparer.Default);

    private readonly INamedTypeSymbol? _additionContract = compilation.GetTypeByMetadataName("System.Numerics.IAdditionOperators`3");

    private sealed record Usage(HashSet<IMethodSymbol> Contracts, HashSet<IMethodSymbol> ForwardedMethods, bool UsesDefault, bool BoxesTypeParameter);

    private readonly record struct Requirements(ImmutableArray<Slot> Slots, bool BoxesTypeParameter);

    internal readonly record struct Slot(IMethodSymbol? Contract, BinaryOperatorKind Kind, string Name);

    internal const string DefaultSlotName = "$jazorWitness_default";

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

    internal bool HasDefaultWitness(IDefaultValueOperation operation)
        => operation.Type is ITypeParameterSymbol type &&
            WitnessContainingMethod(operation) is { } method &&
            SymbolEqualityComparer.Default.Equals(type.DeclaringMethod, method.OriginalDefinition) &&
            GetSlots(method).Any(static slot => slot.Contract is null);

    internal static bool ContainsOpenType(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => ContainsOpenType(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsOpenType) ||
            (named.ContainingType is { } containing && ContainsOpenType(containing)),
        _ => false
    };

    internal IMethodSymbol? GetForwardingCaller(IInvocationOperation operation)
        => operation.TargetMethod.TypeArguments[0] is ITypeParameterSymbol parameter &&
            WitnessContainingMethod(operation) is { } caller &&
            SymbolEqualityComparer.Default.Equals(parameter.DeclaringMethod, caller.OriginalDefinition) &&
            IsEligible(caller)
            ? caller
            : null;

    internal const string DirectCallRequired = "Generic helpers that use runtime type witnesses require a direct call. Use an explicit lambda that calls the helper with a closed type.";
    internal const string ClosedCallRequired = "Generic calls that use runtime type witnesses require a closed type argument or an available forwarding witness.";

    internal ImmutableArray<Slot> GetSlots(IMethodSymbol method)
        => GetRequirements(method).Slots;

    internal bool BoxesTypeParameter(IMethodSymbol method)
        => GetRequirements(method).BoxesTypeParameter;

    private Requirements GetRequirements(IMethodSymbol method)
    {
        method = (method.PartialDefinitionPart ?? method).OriginalDefinition;
        if (!IsEligible(method))
            return new([], false);

        if (_requirements.TryGetValue(method, out var requirements))
            return requirements;

        var contracts = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var usesDefault = false;
        var boxesTypeParameter = false;
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { method };
        var pending = new Queue<IMethodSymbol>();
        pending.Enqueue(method);
        while (pending.Count != 0)
        {
            var current = pending.Dequeue();
            var usage = GetUsage(current);
            contracts.UnionWith(usage.Contracts);
            usesDefault |= usage.UsesDefault;
            boxesTypeParameter |= usage.BoxesTypeParameter;
            // Follow only calls that pass the same open T. A closed call supplies its
            // own implementation. Visit each helper once, including recursive cycles.
            foreach (var target in usage.ForwardedMethods)
                if (visited.Add(target))
                    pending.Enqueue(target);
        }

        var slots = contracts.OrderBy(contract => contract.MetadataName, System.StringComparer.Ordinal)
            .Select(contract => new Slot(contract, BinaryOperatorKind.Add, "$jazorWitness_" + contract.MetadataName))
            .ToImmutableArray();
        if (usesDefault)
            slots = slots.Add(new Slot(null, default, DefaultSlotName));
        requirements = new(slots, boxesTypeParameter);
        _requirements.TryAdd(method, requirements);
        return requirements;
    }

    internal bool IsEligible(IMethodSymbol method)
    {
        method = method.OriginalDefinition;
        return method is { IsStatic: true, DeclaredAccessibility: Accessibility.Private, Arity: 1, MethodKind: MethodKind.Ordinary } &&
            SymbolEqualityComparer.Default.Equals(method.ContainingType, module) &&
            method.DeclaringSyntaxReferences.Length > 0 &&
            !method.Parameters.Any(parameter => parameter.RefKind != RefKind.None || parameter.IsParams);
    }

    private Usage GetUsage(IMethodSymbol method)
    {
        if (_usage.TryGetValue(method, out var usage))
            return usage;

        var contracts = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var usesDefault = false;
        var boxesTypeParameter = false;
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
                // Roslyn binds an omitted default(T) argument as an implicit default in the caller.
                if (candidate is IDefaultValueOperation &&
                    (!candidate.IsImplicit || candidate.Parent is IArgumentOperation { ArgumentKind: ArgumentKind.DefaultValue }) &&
                    !parameter.IsReferenceType && SymbolEqualityComparer.Default.Equals(candidate.Type, parameter))
                    usesDefault = true;

                if (candidate is IConversionOperation conversion &&
                    SymbolEqualityComparer.Default.Equals(conversion.Operand.Type, parameter) &&
                    conversion.GetConversion().IsBoxing)
                    boxesTypeParameter = true;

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

        usage = new(contracts, forwardedMethods, usesDefault, boxesTypeParameter);
        _usage.TryAdd(method, usage);
        return usage;
    }
}
