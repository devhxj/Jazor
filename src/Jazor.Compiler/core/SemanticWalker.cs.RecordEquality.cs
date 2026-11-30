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
        // An arrow invocation snapshots both operands in C# evaluation order.
        // In a typed Equals call a null receiver fails only after the argument runs.
        var left = new Identifier("left");
        var right = new Identifier("right");
        Expression fieldsEqual = new BooleanLiteral(true, "true");
        for (var index = comparison.Fields.Length - 1; index >= 0; index--)
        {
            var (key, type) = comparison.Fields[index];
            Expression first = BuildAliasedPropertyAccess(left, key, optional: false);
            Expression second = BuildAliasedPropertyAccess(right, key, optional: false);
            if (type == SpecialType.System_String)
            {
                first = new LogicalExpression(Operator.NullishCoalescing, first, Null);
                second = new LogicalExpression(Operator.NullishCoalescing, second, Null);
            }

            Expression equal = new NonLogicalBinaryExpression(Operator.StrictEquality, first, second);
            if (type is SpecialType.System_Single or SpecialType.System_Double)
            {
                // CLR floating equality treats NaN as equal and signed zero as equal.
                var bothNaN = new LogicalExpression(Operator.LogicalAnd,
                    new NonLogicalBinaryExpression(Operator.StrictInequality, first, first),
                    new NonLogicalBinaryExpression(Operator.StrictInequality, second, second));
                equal = new LogicalExpression(Operator.LogicalOr, equal, bothNaN);
            }

            fieldsEqual = index == comparison.Fields.Length - 1
                ? equal
                : new LogicalExpression(Operator.LogicalAnd, equal, fieldsEqual);
        }

        var leftMissing = new NonLogicalBinaryExpression(Operator.Equality, left, Null);
        var rightMissing = new NonLogicalBinaryExpression(Operator.Equality, right, Null);
        Expression result = new ConditionalExpression(leftMissing, rightMissing,
            new ConditionalExpression(rightMissing, new BooleanLiteral(false, "false"), fieldsEqual));
        if (comparison.Negated)
            result = new NonUpdateUnaryExpression(Operator.LogicalNot, result);

        var body = new List<Statement>();
        if (comparison.InstanceCall)
            body.Add(new IfStatement(leftMissing, BuildThrowTypeErrorStatement("Record Equals receiver is null."), null));
        body.Add(new ReturnStatement(result));
        var compare = new ArrowFunctionExpression(NodeList.From<Node>(left, right),
            new FunctionBody(NodeList.From(body), strict: true), expression: false, async: false);
        var operands = NodeList.From(Translate<Expression>(comparison.Left, argument),
            Translate<Expression>(comparison.Right, argument));
        return WithOrigin(new CallExpression(compare, operands, optional: false), operation);
    }
}
