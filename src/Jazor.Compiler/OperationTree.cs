// File: OperationTree.cs
// Purpose: Provides focused Roslyn IOperation tree queries used by lowering decisions.
// 这些查询只描述局部语义结构，避免把 Parent 链发展成隐式的全局控制流。
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Generic;

namespace Jazor.Compiler;

/// <summary>
/// Traverses Roslyn operation trees while preserving nested function boundaries.
/// </summary>
/// <remarks>
/// Function-level facts such as <c>yield</c> and <c>await</c> must not leak from a nested
/// lambda/local function into its containing function. Roslyn includes switch clauses, arms,
/// guards and values in <see cref="IOperation.ChildOperations"/>. Following those edges once
/// keeps nested switches linear in the number of bound operations.
/// </remarks>
internal static class OperationTree
{
    internal static bool ContainsYieldOperation(IOperation operation)
        => ContainsOperation(operation, static candidate =>
            candidate.Kind is OperationKind.YieldReturn or OperationKind.YieldBreak);

    internal static bool ContainsOperation(IOperation operation, Func<IOperation, bool> predicate)
    {
        if (predicate(operation))
            return true;

        foreach (var child in operation.ChildOperations)
        {
            // Lambda/local-function bodies own their own async/generator declaration flags.
            if (child is IAnonymousFunctionOperation or ILocalFunctionOperation)
                continue;

            if (ContainsOperation(child, predicate))
                return true;
        }

        return false;
    }

    internal static IEnumerable<IOperation> EnumerateInFunction(IOperation operation,
        Func<IOperation, bool>? includeNestedFunction = null)
    {
        yield return operation;
        foreach (var child in operation.ChildOperations)
        {
            if (child is IAnonymousFunctionOperation or ILocalFunctionOperation && includeNestedFunction?.Invoke(child) != true)
                continue;

            foreach (var nested in EnumerateInFunction(child, includeNestedFunction))
                yield return nested;
        }
    }

}
