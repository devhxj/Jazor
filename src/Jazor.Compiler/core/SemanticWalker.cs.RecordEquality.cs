using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    private Expression BuildStructuralRecordEquality(
        IOperation operation, StructuralRecordEquality.Comparison comparison, SenseArgument argument)
    {
        var compare = BuildRecordEqualityComparer(comparison.Fields, comparison.InstanceCall, comparison.Negated);
        var operands = NodeList.From(Translate<Expression>(comparison.Left, argument),
            Translate<Expression>(comparison.Right, argument));
        return WithOrigin(new CallExpression(compare, operands, optional: false), operation);
    }
    private ArrowFunctionExpression BuildRecordEqualityComparer(
        StructuralRecordEquality.Field[] fields, bool instanceCall, bool negated)
    {
        // An arrow invocation snapshots both operands in C# evaluation order.
        // In a typed Equals call a null receiver fails only after the argument runs.
        var left = new Identifier("left");
        var right = new Identifier("right");
        Expression fieldsEqual = new BooleanLiteral(true, "true");
        for (var index = fields.Length - 1; index >= 0; index--)
        {
            var (key, type, children) = fields[index];
            Expression first = BuildAliasedPropertyAccess(left, key, optional: false);
            Expression second = BuildAliasedPropertyAccess(right, key, optional: false);
            if (type == SpecialType.System_String)
            {
                first = new LogicalExpression(Operator.NullishCoalescing, first, Null);
                second = new LogicalExpression(Operator.NullishCoalescing, second, Null);
            }

            Expression equal = new NonLogicalBinaryExpression(Operator.StrictEquality, first, second);
            if (children is not null)
            {
                // Snapshot member reads before recursing, just like the root operands.
                equal = new CallExpression(BuildRecordEqualityComparer(children, false, false),
                    NodeList.From(first, second), optional: false);
            }
            else if (type is SpecialType.System_Single or SpecialType.System_Double)
            {
                // Snapshot the projections first so the NaN test never re-reads a host getter.
                var x = new Identifier("x");
                var y = new Identifier("y");
                var bothNaN = new LogicalExpression(Operator.LogicalAnd,
                    new NonLogicalBinaryExpression(Operator.StrictInequality, x, x),
                    new NonLogicalBinaryExpression(Operator.StrictInequality, y, y));
                var sameNumber = new LogicalExpression(Operator.LogicalOr,
                    new NonLogicalBinaryExpression(Operator.StrictEquality, x, y), bothNaN);
                var compareNumbers = new ArrowFunctionExpression(NodeList.From<Node>(x, y),
                    sameNumber, expression: true, async: false);
                equal = new CallExpression(compareNumbers, NodeList.From(first, second), optional: false);
            }

            fieldsEqual = index == fields.Length - 1
                ? equal
                : new LogicalExpression(Operator.LogicalAnd, equal, fieldsEqual);
        }

        var leftMissing = new NonLogicalBinaryExpression(Operator.Equality, left, Null);
        var rightMissing = new NonLogicalBinaryExpression(Operator.Equality, right, Null);
        Expression result = new ConditionalExpression(leftMissing, rightMissing,
            new ConditionalExpression(rightMissing, new BooleanLiteral(false, "false"), fieldsEqual));
        // Synthesized operators and typed Equals both short-circuit on reference identity.
        result = new LogicalExpression(Operator.LogicalOr,
            new NonLogicalBinaryExpression(Operator.StrictEquality, left, right), result);
        if (negated)
            result = new NonUpdateUnaryExpression(Operator.LogicalNot, result);

        var body = new List<Statement>();
        if (instanceCall)
            body.Add(new IfStatement(leftMissing, BuildThrowTypeErrorStatement("Record Equals receiver is null."), null));
        body.Add(new ReturnStatement(result));
        return new ArrowFunctionExpression(NodeList.From<Node>(left, right),
            new FunctionBody(NodeList.From(body), strict: true), expression: false, async: false);
    }

}
