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
    private readonly ConcurrentDictionary<IMethodSymbol, ImmutableArray<Slot>> _slots = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IMethodSymbol, bool> _boxing = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IMethodSymbol, Usage> _usage = new(SymbolEqualityComparer.Default);

    private readonly INamedTypeSymbol? _additionContract = compilation.GetTypeByMetadataName("System.Numerics.IAdditionOperators`3");

    private sealed record Usage(HashSet<IMethodSymbol> Contracts, HashSet<IMethodSymbol> ForwardedMethods, bool UsesDefault, bool BoxesTypeParameter);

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

    internal bool BoxesTypeParameter(IMethodSymbol method)
    {
        method = (method.PartialDefinitionPart ?? method).OriginalDefinition;
        return IsSameModuleGenericMethod(method) && _boxing.GetOrAdd(method, FindBoxing);
    }

    private bool FindBoxing(IMethodSymbol method)
    {
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { method };
        var pending = new Queue<IMethodSymbol>();
        pending.Enqueue(method);
        while (pending.Count != 0)
        {
            var usage = GetUsage(pending.Dequeue());
            if (usage.BoxesTypeParameter)
                return true;

            foreach (var target in usage.ForwardedMethods)
                if (visited.Add(target))
                    pending.Enqueue(target);
        }

        return false;
    }

    internal ImmutableArray<Slot> GetSlots(IMethodSymbol method)
    {
        method = (method.PartialDefinitionPart ?? method).OriginalDefinition;
        if (!IsEligible(method))
            return [];

        if (_slots.TryGetValue(method, out var cachedSlots))
            return cachedSlots;

        var contracts = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var usesDefault = false;
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { method };
        var pending = new Queue<IMethodSymbol>();
        pending.Enqueue(method);
        while (pending.Count != 0)
        {
            var current = pending.Dequeue();
            var usage = GetUsage(current);
            contracts.UnionWith(usage.Contracts);
            usesDefault |= usage.UsesDefault;
            // Follow only calls that pass the same open T. A closed call supplies its
            // own implementation. Visit each helper once, including recursive cycles.
            foreach (var target in usage.ForwardedMethods)
                if (IsEligible(target) && visited.Add(target))
                    pending.Enqueue(target);
        }

        var slots = contracts.OrderBy(contract => contract.MetadataName, System.StringComparer.Ordinal)
            .Select(contract => new Slot(contract, BinaryOperatorKind.Add, "$jazorWitness_" + contract.MetadataName))
            .ToImmutableArray();
        if (usesDefault)
            slots = slots.Add(new Slot(null, default, DefaultSlotName));
        _slots.TryAdd(method, slots);
        return slots;
    }

    internal bool IsEligible(IMethodSymbol method)
    {
        method = method.OriginalDefinition;
        return IsSameModuleGenericMethod(method) && method.DeclaredAccessibility == Accessibility.Private &&
            !method.Parameters.Any(parameter => parameter.RefKind != RefKind.None || parameter.IsParams);
    }

    private bool IsSameModuleGenericMethod(IMethodSymbol method)
        => method is { IsStatic: true, Arity: 1, MethodKind: MethodKind.Ordinary } &&
            SymbolEqualityComparer.Default.Equals(method.ContainingType, module) &&
            method.DeclaringSyntaxReferences.Length > 0;

    private static bool BoxesParameter(IOperation operation, ITypeParameterSymbol parameter)
        => operation is IConversionOperation conversion &&
            SymbolEqualityComparer.Default.Equals(conversion.Operand.Type, parameter) &&
            conversion.GetConversion().IsBoxing;

    private static bool ReturnedDelegateBoxesParameter(IOperation? value, IBlockOperation? block, int index, ITypeParameterSymbol parameter, IOperation functionBody)
    {
        while (true)
        {
            switch (value)
            {
                case IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }:
                    return OperationTree.EnumerateInFunction(lambda.Body).Any(item => BoxesParameter(item, parameter));
                case IConversionOperation { IsImplicit: true, Operand: IConditionalOperation conditional }:
                    value = conditional;
                    break;
                case IConditionalOperation conditional:
                    if (conditional.Condition.ConstantValue is { HasValue: true, Value: bool condition })
                        return ReturnedDelegateBoxesParameter(condition ? conditional.WhenTrue : conditional.WhenFalse, null, 0, parameter, functionBody);
                    return ReturnedDelegateBoxesParameter(conditional.WhenTrue, null, 0, parameter, functionBody) ||
                        ReturnedDelegateBoxesParameter(conditional.WhenFalse, null, 0, parameter, functionBody);
                case ILocalReferenceOperation { Local.RefKind: RefKind.None, Type.TypeKind: TypeKind.Delegate } local:
                    value = block is not null && index > 0 ? FindDelegateValue(block, ref index, local.Local) : null;
                    if (value is null)
                        return MayReturnBoxingDelegate(local.Local, parameter, functionBody);
                    break;
                default:
                    return false;
            }
        }
    }

    private static bool MayReturnBoxingDelegate(ILocalSymbol local, ITypeParameterSymbol parameter, IOperation functionBody)
    {
        // A join can supply several bindings. Follow only locals relevant to the
        // returned delegate, without approximating unrelated nested function bodies.
        var bindings = OperationTree.EnumerateInFunction(functionBody).Select<IOperation, (ILocalSymbol? Local, IOperation? Value)>(static operation => operation switch
        {
            IVariableDeclaratorOperation { Initializer.Value: { } value } declaration => (declaration.Symbol, (IOperation?)value),
            ISimpleAssignmentOperation { IsRef: false, Target: ILocalReferenceOperation target } assignment => (target.Local, assignment.Value),
            _ => (null, null)
        }).Where(static binding => binding.Local is not null).ToLookup(static binding => binding.Local!, SymbolEqualityComparer.Default);

        var seen = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default) { local };
        var pending = new Queue<IOperation>();
        EnqueueBindings(local);
        while (pending.Count > 0)
        {
            switch (pending.Dequeue())
            {
                case IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }:
                    if (OperationTree.EnumerateInFunction(lambda.Body).Any(item => BoxesParameter(item, parameter)))
                        return true;
                    break;
                case ILocalReferenceOperation alias when seen.Add(alias.Local):
                    EnqueueBindings(alias.Local);
                    break;
                case IConversionOperation { IsImplicit: true, Operand: IConditionalOperation conditional }:
                    pending.Enqueue(conditional);
                    break;
                case IConditionalOperation { WhenFalse: { } whenFalse } conditional:
                    pending.Enqueue(conditional.WhenTrue);
                    pending.Enqueue(whenFalse);
                    break;
            }
        }
        return false;

        void EnqueueBindings(ILocalSymbol symbol)
        {
            foreach (var (_, value) in bindings[symbol])
                pending.Enqueue(value!);
        }
    }

    private static IOperation? FindDelegateValue(IBlockOperation block, ref int index, ILocalSymbol local)
    {
        // A plain local assignment establishes the delegate used by a later return.
        // Unrelated constant declarations have no side effects. Stop at other
        // statements: their evaluation may write the local or merge control flow.
        while (--index >= 0)
        {
            var statement = block.Operations[index];
            if (statement is IExpressionStatementOperation
                {
                    Operation: ISimpleAssignmentOperation { IsRef: false, Target: ILocalReferenceOperation target } assignment
                } && SymbolEqualityComparer.Default.Equals(target.Local, local))
                return assignment.Value;

            if (statement is not IVariableDeclarationGroupOperation { Declarations.Length: 1 } group ||
                group.Declarations[0].Declarators.Length != 1)
                return null;

            var declaration = group.Declarations[0].Declarators[0];
            if (declaration.Symbol.RefKind != RefKind.None)
                return null;
            var initializer = declaration.Initializer?.Value;
            if (SymbolEqualityComparer.Default.Equals(local, declaration.Symbol))
                return initializer;
            if (initializer is not { ConstantValue.HasValue: true })
                return null;
        }

        return null;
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

                // A returned delegate exposes its body at the closed call site.
                // Other nested functions may be unused and remain outside this scan.
                if (BoxesParameter(candidate, parameter) ||
                    candidate is IReturnOperation returned && ReturnedDelegateBoxesParameter(returned.ReturnedValue,
                        returned.Parent as IBlockOperation, (returned.Parent as IBlockOperation)?.Operations.IndexOf(returned) ?? 0, parameter, operation))
                    boxesTypeParameter = true;

                if (candidate is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: { } contract } binary &&
                    SymbolEqualityComparer.Default.Equals(binary.ConstrainedToType, parameter) &&
                    SymbolEqualityComparer.Default.Equals(contract.ContainingType.OriginalDefinition, _additionContract) &&
                    contract.MetadataName is "op_Addition" or "op_CheckedAddition")
                    contracts.Add(contract.OriginalDefinition);

                if (candidate is IInvocationOperation { TargetMethod.Arity: 1 } call &&
                    SymbolEqualityComparer.Default.Equals(call.TargetMethod.TypeArguments[0], parameter) &&
                    IsSameModuleGenericMethod(call.TargetMethod.OriginalDefinition))
                    forwardedMethods.Add(call.TargetMethod.OriginalDefinition);
            }
        }

        usage = new(contracts, forwardedMethods, usesDefault, boxesTypeParameter);
        _usage.TryAdd(method, usage);
        return usage;
    }
}
