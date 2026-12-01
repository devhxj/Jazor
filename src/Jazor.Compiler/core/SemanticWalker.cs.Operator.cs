using Acornima;
using Acornima.Ast;
using ECMAScript.Contract;
using System.Collections.Generic;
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

        if (LibraryImports?.ContainsMember(method) == true &&
            TryBuildImportedModuleMember(method.ContainingType, Util.GetConfigOrSymbolName(method), argument, out var imported, method))
            return new CallExpression(imported!, NodeList.From(operands), optional: false);

        // Source syntax alone does not guarantee that the class will have a runtime artifact.
        if (!Util.IsSourceRuntimeOperator(method) || !TryGetCurrentModuleDeclaredName(method.ContainingType, out var name))
            return null;

        var callee = new MemberExpression(new Identifier(name),
            new Identifier(Util.GetConfigOrSymbolName(method)), computed: false, optional: false);
        return new CallExpression(callee, NodeList.From(operands), optional: false);
    }

    private bool HasEmittedSourceOperator(IMethodSymbol method)
        => LibraryImports?.ContainsMember(method) == true ||
            Util.IsSourceRuntimeOperator(method) && TryGetCurrentModuleDeclaredName(method.ContainingType, out _);

    private Expression? TryBuildLiftedOperatorCall(
        IMethodSymbol? method,
        IOperation operation,
        SenseArgument argument,
        List<Expression> operands,
        Func<IReadOnlyList<Expression>, Expression>? intrinsic = null)
    {
        // Cache both operands before the null test: lifting skips the operator body,
        // but each operand still evaluates exactly once even when the left is null.
        var slots = operands.Select((_, index) => (Expression)AllocatePropertyMutationTemp(operation, argument, $"lifted{index}")).ToList();
        var call = (method is null ? null : TryBuildBoundOperatorCall(method, operation, argument, slots)) ?? intrinsic?.Invoke(slots);
        if (call is null)
            return null;

        var sequence = new List<Expression>();
        for (var index = 0; index < slots.Count; index++)
        {
            argument.AddVarDeclarator(new VariableDeclarator(slots[index], null), _recursionDepth);
            sequence.Add(new AssignmentExpression(Operator.Assignment, slots[index], operands[index]));
        }

        var leftMissing = new NonLogicalBinaryExpression(Operator.StrictEquality, slots[0], Null);
        Expression missing = leftMissing;
        Expression missingResult = Null;
        if (slots.Count == 2)
        {
            var rightMissing = new NonLogicalBinaryExpression(Operator.StrictEquality, slots[1], Null);
            missing = new LogicalExpression(Operator.LogicalOr, leftMissing, rightMissing);
            missingResult = (operation as IBinaryOperation)?.OperatorKind switch
            {
                BinaryOperatorKind.Equals => new NonLogicalBinaryExpression(Operator.StrictEquality, slots[0], slots[1]),
                BinaryOperatorKind.NotEquals => new NonLogicalBinaryExpression(Operator.StrictInequality, slots[0], slots[1]),
                BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or
                    BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual => new BooleanLiteral(false, "false"),
                _ => Null
            };
        }

        sequence.Add(new ConditionalExpression(missing, missingResult, call));
        return new SequenceExpression(NodeList.From(sequence));
    }

    private bool IsIntrinsicBigIntegerOperator(IMethodSymbol method)
        => method.ContainingType.ToDisplayString(Jazor.Common.Format.NameFormat) == "System.Numerics.BigInteger" &&
            TryGetWhiteListValue(WhiteList.Members, method, out _, out var entry) && entry.Op == Op.Allowed;

    private static Expression BuildIntrinsicBigIntegerBinary(
        IMethodSymbol method, Operator kind, Expression left, Expression right)
    {
        // Mixed operators can bind to a CLR Number-width argument (e.g. shift counts).
        // The JavaScript BigInt operator requires both numeric operands to be BigInt.
        if (method.Parameters[0].Type.SpecialType == SpecialType.System_Int32)
            left = new CallExpression(new Identifier("BigInt"), NodeList.From(left), optional: false);
        if (method.Parameters[1].Type.SpecialType == SpecialType.System_Int32)
            right = new CallExpression(new Identifier("BigInt"), NodeList.From(right), optional: false);
        return new NonLogicalBinaryExpression(kind, left, right);
    }

    private Expression BuildSourceConditionalOperator(
        IBinaryOperation operation,
        SenseArgument argument,
        Expression left,
        Expression right)
    {
        var method = operation.OperatorMethod!;
        var truth = Util.GetConditionalTruthOperator(method, operation.OperatorKind == BinaryOperatorKind.ConditionalAnd);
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
        if (operation.IsLifted)
        {
            return TryBuildLiftedOperatorCall(method, operation, argument, [operand],
                IsIntrinsicBigIntegerOperator(method)
                    ? values => new NonLogicalBinaryExpression(
                        operation.Kind == OperationKind.Increment ? Operator.Addition : Operator.Subtraction,
                        values[0], new BigIntLiteral(System.Numerics.BigInteger.One, "1n"))
                    : null)
                ?? HandleTransformationFailure<Expression>(operation, "Lifted update requires an implemented nullable operator protocol.");
        }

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

        if (operation.IsLifted)
        {
            if (!operation.InConversion.IsIdentity || !operation.OutConversion.IsIdentity)
                return HandleTransformationFailure<Expression>(operation, "Lifted compound assignment requires an implemented nullable conversion protocol.");

            return TryBuildLiftedOperatorCall(method, operation, argument, [left, right],
                IsIntrinsicBigIntegerOperator(method)
                    ? values => BuildIntrinsicBigIntegerBinary(method, GetCompoundAssignmentOperators(operation.OperatorKind).Binary, values[0], values[1])
                    : null)
                ?? HandleTransformationFailure<Expression>(operation, "Lifted compound assignment requires an implemented nullable operator protocol.");
        }

        if (HasEmittedSourceOperator(method))
        {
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

        if (conversion is { IsImplicit: true, IsNumeric: true })
        {
            var sourceMapper = GetMapperType(source).Mapper;
            var targetMapper = GetMapperType(target).Mapper;
            if (targetMapper is TypeMapper.Number or TypeMapper.BigInt &&
                (sourceMapper is TypeMapper.Number or TypeMapper.BigInt || source.SpecialType == SpecialType.System_Char))
            {
                // Roslyn binds an implicit conversion on each side of a source
                // operator. Only carrier changes and single-precision rounding
                // need runtime work for numeric widening.
                if (source.SpecialType == SpecialType.System_Char)
                {
                    value = new CallExpression(
                        new MemberExpression(value, new Identifier("charCodeAt"), computed: false, optional: false),
                        NodeList.From<Expression>(new NumericLiteral(0, "0")), optional: false);
                }

                if (targetMapper == TypeMapper.BigInt)
                    return sourceMapper == TypeMapper.BigInt ? value :
                        new CallExpression(new Identifier("BigInt"), NodeList.From(value), optional: false);

                if (sourceMapper == TypeMapper.BigInt)
                    value = new CallExpression(new Identifier("Number"), NodeList.From(value), optional: false);

                return target.SpecialType == SpecialType.System_Single
                    ? new CallExpression(new MemberExpression(new Identifier("Math"), new Identifier("fround"),
                        computed: false, optional: false), NodeList.From(value), optional: false)
                    : value;
            }
        }

        return HandleTransformationFailure<Expression>(operation,
            $"Compound assignment conversion from '{source}' to '{target}' requires an implemented conversion protocol.");
    }

    private void RejectInstanceMutationOperator(IOperation operation, IMethodSymbol method)
    {
        if (!method.IsStatic)
            HandleTransformationFailure<Expression>(operation, "Instance update and compound-assignment operators require a separate mutation protocol.");
    }
}
