using Acornima;
using System.Collections.Generic;
using Acornima.Ast;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    private Expression? TryBuildBoundOperatorCall(
        IMethodSymbol method,
        IOperation operation,
        SenseArgument argument,
        List<Expression> operands)
    {
        if (GetWhiteListExpression(method, argument, operands, out _, operation) is { } mapped)
            return mapped;

        // Source syntax alone does not guarantee that the class will have a runtime artifact.
        if (!HasEmittedSourceOperator(method) || !TryGetCurrentModuleDeclaredName(method.ContainingType, out var name))
            return null;

        var callee = new MemberExpression(new Identifier(name),
            new Identifier(Util.GetConfigOrSymbolName(method)), computed: false, optional: false);
        return new CallExpression(callee, NodeList.From(operands), optional: false);
    }

    private bool HasEmittedSourceOperator(IMethodSymbol method)
        => Util.IsSourceRuntimeOperator(method) && TryGetCurrentModuleDeclaredName(method.ContainingType, out _);

    private Expression BuildSourceConditionalOperator(
        IBinaryOperation operation,
        SenseArgument argument,
        Expression left,
        Expression right)
    {
        var method = operation.OperatorMethod!;
        var truthName = operation.OperatorKind == BinaryOperatorKind.ConditionalAnd ? "op_False" : "op_True";
        var operandType = method.Parameters[0].Type;
        // C# pairs the bound binary operator with the truth operator for the same
        // operand type. The truth call determines whether the right side runs at all.
        var truth = method.ContainingType.GetMembers(truthName).OfType<IMethodSymbol>()
            .FirstOrDefault(candidate => candidate.IsStatic && candidate.Parameters.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(candidate.Parameters[0].Type, operandType));
        if (truth is null)
            return HandleTransformationFailure<Expression>(operation, "The selected conditional operator requires a matching true/false operator.");

        var temp = CreatePropertyMutationTemp(operation, argument, "conditionalLeft");
        var test = TryBuildBoundOperatorCall(truth, operation, argument, [temp]);
        if (test is null)
            return HandleTransformationFailure<Expression>(operation, "The conditional truth operator requires an emitted implementation.");
        var combined = TryBuildBoundOperatorCall(method, operation, argument, [temp, right])!;
        return new SequenceExpression(NodeList.From<Expression>(
            new AssignmentExpression(Operator.Assignment, temp, left),
            new ConditionalExpression(test, temp, combined)));
    }

    private Expression? TryBuildUpdateOperatorCall(
        IIncrementOrDecrementOperation operation,
        SenseArgument argument,
        Expression operand,
        bool usesMutationBridge = false)
    {
        var method = operation.OperatorMethod!;
        RejectInstanceMutationOperator(operation, method);
        var result = TryBuildBoundOperatorCall(method, operation, argument, [operand]);
        if (result is not null || IsPassThroughCustomOperatorFallbackAllowed(method) ||
            CanPassThroughIntrinsicIncrementOrDecrement(operation))
            return result;

        var mapping = usesMutationBridge ? "whitelist/ECMAScript" : "whitelist";
        return HandleTransformationFailure<Expression>(operation,
            $"Increment/decrement operator '{method.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)}' requires an explicit {mapping} mapping and cannot fall back to raw JavaScript update semantics.");
    }

    private Expression? TryBuildCompoundOperatorCall(
        ICompoundAssignmentOperation operation,
        SenseArgument argument,
        Expression left,
        Expression right,
        bool usesMutationBridge = false)
    {
        var method = operation.OperatorMethod!;
        RejectInstanceMutationOperator(operation, method);

        if (HasEmittedSourceOperator(method))
        {
            if (operation.IsLifted)
                return HandleTransformationFailure<Expression>(operation, "Lifted source compound assignments require a nullable read/write protocol.");

            // InConversion executes as part of evaluating the left argument. OutConversion
            // executes only after the operator returns and before the setter/writeback begins.
            var targetType = operation.Target.Type!;
            left = ApplyCompoundOperatorConversion(operation, argument, operation.InConversion, targetType, method.Parameters[0].Type, left);
            var result = TryBuildBoundOperatorCall(method, operation, argument, [left, right])!;
            return ApplyCompoundOperatorConversion(operation, argument, operation.OutConversion, method.ReturnType, targetType, result);
        }

        var mapped = TryBuildBoundOperatorCall(method, operation, argument, [left, right]);
        if (mapped is not null || IsPassThroughCustomOperatorFallbackAllowed(method))
            return mapped;

        var mapping = usesMutationBridge ? "whitelist/ECMAScript" : "whitelist";
        return HandleTransformationFailure<Expression>(operation,
            $"Compound assignment operator '{method.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)}' requires an explicit {mapping} mapping and cannot fall back to raw JavaScript compound semantics.");
    }

    private Expression ApplyCompoundOperatorConversion(
        ICompoundAssignmentOperation operation,
        SenseArgument argument,
        CommonConversion conversion,
        ITypeSymbol source,
        ITypeSymbol target,
        Expression value)
    {
        if (conversion.IsIdentity || conversion is { IsImplicit: true, IsReference: true })
            return value;

        if (conversion.MethodSymbol is { } method &&
            TryBuildBoundOperatorCall(method, operation, argument, [value]) is { } converted)
            return converted;

        if (conversion.IsNumeric && IntegralWidth(target) is { Bits: > 0 } width &&
            (IntegralWidth(source).Bits > 0 || source.SpecialType is SpecialType.System_Single or SpecialType.System_Double))
            return ConvertIntegralValue(value, source, width, operation.IsChecked);

        return HandleTransformationFailure<Expression>(operation,
            $"Compound assignment conversion from '{source}' to '{target}' requires an implemented conversion protocol.");
    }

    private void RejectInstanceMutationOperator(IOperation operation, IMethodSymbol method)
    {
        if (!method.IsStatic)
            HandleTransformationFailure<Expression>(operation, "Instance update and compound-assignment operators require a separate mutation protocol.");
    }
}
