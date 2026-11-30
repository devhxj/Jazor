using System.Collections.Generic;
using Acornima.Ast;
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

        if (!Util.IsSourceRuntimeOperator(method))
            return null;

        // Calls require an emitted class. Source syntax alone does not guarantee
        // that the class belongs to the current module's runtime artifact.
        if (!TryGetCurrentModuleDeclaredName(method.ContainingType, out var name))
            return HandleTransformationFailure<Expression>(operation,
                $"Source operator '{method.ToDisplayString()}' requires an emitted runtime class.");

        var callee = new MemberExpression(new Identifier(name),
            new Identifier(Util.GetConfigOrSymbolName(method)), computed: false, optional: false);
        return new CallExpression(callee, NodeList.From(operands), optional: false);
    }
}
