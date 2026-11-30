using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    internal ConstrainedOperatorWitness? OperatorWitnesses { get; init; }

    private void AppendOperatorWitnesses(IInvocationOperation operation, SenseArgument argument, List<Expression> arguments)
    {
        if (OperatorWitnesses is not { } witnesses || witnesses.GetSlots(operation.TargetMethod) is not { IsDefaultOrEmpty: false } slots)
            return;

        var type = operation.TargetMethod.TypeArguments[0];
        if (witnesses.GetForwardingCaller(operation) is { } caller)
        {
            var available = witnesses.GetSlots(caller);
            foreach (var slot in slots)
            {
                var forwarded = available.FirstOrDefault(candidate => SymbolEqualityComparer.Default.Equals(candidate.Contract, slot.Contract));
                arguments.Add(forwarded.Name is { } name
                    ? new Identifier(name)
                    : HandleTransformationFailure<Expression>(operation, "Generic forwarding requires the caller to supply the same constrained operator witness."));
            }
            return;
        }

        if (type is not INamedTypeSymbol concrete || ConstrainedOperatorWitness.ContainsOpenOperatorType(concrete))
            HandleTransformationFailure<Node>(operation, ConstrainedOperatorWitness.ClosedCallRequired);
        else
            foreach (var slot in slots)
                arguments.Add(BuildOperatorWitness(operation, argument, concrete, slot));
    }

    private Expression BuildOperatorWitness(
        IInvocationOperation operation, SenseArgument argument, INamedTypeSymbol concrete, ConstrainedOperatorWitness.Slot slot)
    {
        var left = new Identifier("$left");
        var right = new Identifier("$right");
        var isChecked = slot.Contract.MetadataName == "op_CheckedAddition";
        Expression? body = null;
        if (IntegralWidth(concrete).Bits > 0)
            body = IntegralBinary(slot.Kind, left, right, concrete, isChecked);
        else if (concrete.SpecialType == SpecialType.System_Double)
            body = new NonLogicalBinaryExpression(Operator.Addition, left, right);
        else if (concrete.SpecialType == SpecialType.System_Single)
            body = NumericCall("Math", "fround", new NonLogicalBinaryExpression(Operator.Addition, left, right));
        else
        {
            // Ask Roslyn for the concrete implementation of the precise constructed interface
            // member. Checked addition may inherit the standard interface fallback to addition.
            var contract = slot.Contract.ContainingType.Construct(concrete, concrete, concrete);
            var member = contract.GetMembers(slot.Contract.Name).OfType<IMethodSymbol>()
                .Single(candidate => SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, slot.Contract));
            var implementation = concrete.FindImplementationForInterfaceMember(member) as IMethodSymbol;
            if (isChecked && (implementation is null ||
                SymbolEqualityComparer.Default.Equals(implementation.OriginalDefinition, slot.Contract)))
            {
                var uncheckedMember = contract.GetMembers("op_Addition").OfType<IMethodSymbol>().Single();
                implementation = concrete.FindImplementationForInterfaceMember(uncheckedMember) as IMethodSymbol;
            }

            if (implementation is { ContainingType.TypeKind: not TypeKind.Interface })
                body = TryBuildBoundOperatorCall(implementation, operation, argument, [left, right]);
        }

        if (body is null)
            return HandleTransformationFailure<Expression>(operation,
                $"Constrained operator '{slot.Contract.ToDisplayString()}' has no supported implementation for '{concrete.ToDisplayString()}'.");

        // Creating the callable does not evaluate operands. The body of the generic helper
        // invokes it after the two authored operands have evaluated in their original order.
        return new ArrowFunctionExpression(NodeList.From<Node>(left, right), body, expression: true, async: false);
    }
}
