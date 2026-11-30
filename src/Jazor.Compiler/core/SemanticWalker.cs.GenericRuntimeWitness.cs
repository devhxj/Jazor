using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    internal GenericRuntimeWitness? RuntimeWitnesses { get; init; }

    private void RejectGenericSourceStructBoxing(IOperation operation, IMethodSymbol method)
    {
        // A closed binding exposes T's concrete carrier. The witness scan follows
        // same-T calls between eligible private helpers without adding call arguments.
        if (RuntimeWitnesses is { } witnesses && method.Arity == 1 &&
            IsLoweredReadonlyStruct(method.TypeArguments[0]) && witnesses.BoxesTypeParameter(method))
            HandleTransformationFailure<Node>(operation, "Boxing a readonly source struct requires an independent CLR object identity.");
    }

    private void AppendRuntimeWitnesses(IInvocationOperation operation, SenseArgument argument, List<Expression> arguments)
    {
        if (RuntimeWitnesses is not { } witnesses || operation.TargetMethod.Arity != 1)
            return;

        var type = operation.TargetMethod.TypeArguments[0];
        if (witnesses.GetSlots(operation.TargetMethod) is not { IsDefaultOrEmpty: false } slots)
            return;

        if (witnesses.GetForwardingCaller(operation) is { } caller)
        {
            var available = witnesses.GetSlots(caller);
            foreach (var slot in slots)
            {
                var forwarded = available.FirstOrDefault(candidate => SymbolEqualityComparer.Default.Equals(candidate.Contract, slot.Contract));
                arguments.Add(forwarded.Name is { } name
                    ? new Identifier(name)
                    : HandleTransformationFailure<Expression>(operation, "Generic forwarding requires the caller to supply the same runtime type witness."));
            }
            return;
        }

        if (GenericRuntimeWitness.ContainsOpenType(type))
            HandleTransformationFailure<Node>(operation, GenericRuntimeWitness.ClosedCallRequired);
        else
            foreach (var slot in slots)
                arguments.Add(slot.Contract is null
                    // Materialize inside the generic body. A helper may evaluate default repeatedly
                    // or may return before it reaches the default expression.
                    ? new ArrowFunctionExpression(NodeList.Empty<Node>(),
                        BuildDefaultValueExpression(operation, type, argument), expression: true, async: false)
                    : type is INamedTypeSymbol concrete
                        ? BuildOperatorWitness(operation, argument, concrete, slot.Contract, slot.Kind)
                        : HandleTransformationFailure<Expression>(operation, GenericRuntimeWitness.ClosedCallRequired));
    }

    private Expression BuildOperatorWitness(
        IInvocationOperation operation, SenseArgument argument, INamedTypeSymbol concrete, IMethodSymbol operatorContract, BinaryOperatorKind kind)
    {
        var left = new Identifier("$left");
        var right = new Identifier("$right");
        var isChecked = operatorContract.MetadataName == "op_CheckedAddition";
        Expression? body = null;
        if (IntegralWidth(concrete).Bits > 0)
            body = IntegralBinary(kind, left, right, concrete, isChecked);
        else if (concrete.SpecialType == SpecialType.System_Double)
            body = new NonLogicalBinaryExpression(Operator.Addition, left, right);
        else if (concrete.SpecialType == SpecialType.System_Single)
            body = NumericCall("Math", "fround", new NonLogicalBinaryExpression(Operator.Addition, left, right));
        else
        {
            // Ask Roslyn for the concrete implementation of the precise constructed interface
            // member. Checked addition may inherit the standard interface fallback to addition.
            var contract = operatorContract.ContainingType.Construct(concrete, concrete, concrete);
            var member = contract.GetMembers(operatorContract.Name).OfType<IMethodSymbol>()
                .Single(candidate => SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, operatorContract));
            var implementation = concrete.FindImplementationForInterfaceMember(member) as IMethodSymbol;
            if (isChecked && (implementation is null ||
                SymbolEqualityComparer.Default.Equals(implementation.OriginalDefinition, operatorContract)))
            {
                var uncheckedMember = contract.GetMembers("op_Addition").OfType<IMethodSymbol>().Single();
                implementation = concrete.FindImplementationForInterfaceMember(uncheckedMember) as IMethodSymbol;
            }

            if (implementation is { ContainingType.TypeKind: not TypeKind.Interface })
                body = TryBuildBoundOperatorCall(implementation, operation, argument, [left, right]);
        }

        if (body is null)
            return HandleTransformationFailure<Expression>(operation,
                $"Constrained operator '{operatorContract.ToDisplayString()}' has no supported implementation for '{concrete.ToDisplayString()}'.");

        // Creating the callable does not evaluate operands. The body of the generic helper
        // invokes it after the two authored operands have evaluated in their original order.
        return new ArrowFunctionExpression(NodeList.From<Node>(left, right), body, expression: true, async: false);
    }
}
