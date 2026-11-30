// File: EventLowering.cs
// Purpose: Contains the shared lowering model for supported C# event operations.
// 将事件订阅/取消映射到明确的 JavaScript runtime seam，避免把 CLR event identity 误当作原生 JS 能力。
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

/// <summary>
/// Defines the compiler-owned runtime protocol for field-like events.
/// </summary>
/// <remarks>
/// C# events are multicast delegates rather than ordinary writable properties. The generated
/// names are deliberately outside the C# identifier domain, so source members cannot collide
/// with the storage and helper protocol. Both declaration emission and operation lowering use
/// this class to keep the protocol symbol-bound and deterministic.
/// </remarks>
internal static class EventLowering
{
    public static bool IsDelegateComposition(BinaryOperatorKind kind, ITypeSymbol? type)
        => kind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract && type?.TypeKind == TypeKind.Delegate;

    public static bool IsEventOrDelegateBinaryOperation(IBinaryOperation operation)
    {
        if (operation.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals)
        {
            // A snapshot can escape through a local, parameter or return. Roslyn may also bind
            // delegate-constrained generics to the operators declared on Delegate/MulticastDelegate.
            if (operation.OperatorMethod is { } method)
                return IsDelegateType(method.ContainingType);
            if (IsDelegateType(operation.LeftOperand.Type) && IsDelegateType(operation.RightOperand.Type))
                return true;
        }

        return IsEventReference(operation.LeftOperand) || IsEventReference(operation.RightOperand);
    }

    public static bool IsNullComparison(IBinaryOperation operation)
        // Inspect the converted constant. A user-defined conversion can turn null into a handler.
        => operation.LeftOperand.ConstantValue is { HasValue: true, Value: null } ||
           operation.RightOperand.ConstantValue is { HasValue: true, Value: null };

    public static string? GetBinaryOperationError(IBinaryOperation operation)
    {
        if (operation.OperatorKind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals))
            return "Only comparisons with null are supported for field-like event values.";

        if (IsNullComparison(operation))
            return null;

        var left = GetEqualityDelegateType(operation.LeftOperand);
        var right = GetEqualityDelegateType(operation.RightOperand);
        if (left?.TypeKind == TypeKind.Delegate && SymbolEqualityComparer.Default.Equals(left, right))
            return null;

        return "Delegate equality requires a known common delegate type to compare invocation lists. Only comparisons with a compile-time null are supported for erased delegate types.";
    }

    private static ITypeSymbol? GetEqualityDelegateType(IOperation operation)
    {
        while (operation is IConversionOperation conversion && conversion.IsImplicit && conversion.Conversion.IsReference &&
               conversion.Type?.TypeKind != TypeKind.Delegate)
            operation = conversion.Operand;

        return operation.Type;
    }

    private static bool IsDelegateType(ITypeSymbol? type)
        => type is { TypeKind: TypeKind.Delegate } or { SpecialType: SpecialType.System_Delegate or SpecialType.System_MulticastDelegate };

    public static bool IsEventReference(IOperation operation)
    {
        while (operation is IConversionOperation conversion && (conversion.Conversion.IsIdentity || conversion.Conversion.IsReference))
            operation = conversion.Operand;

        return operation is IEventReferenceOperation;
    }

    public static bool HasFieldLikeStorage(IEventSymbol symbol)
        => !symbol.IsAbstract && symbol.AddMethod!.IsImplicitlyDeclared;

    public static bool IsSupportedEvent(IEventSymbol eventSymbol, out string reason)
    {
        var owner = eventSymbol.ContainingType;
        if (owner.TypeKind is not (TypeKind.Class or TypeKind.Interface) || owner.IsRecord)
        {
            reason = "event storage is only supported on non-record runtime member classes.";
            return false;
        }

        if ((owner.TypeKind == TypeKind.Interface && (eventSymbol.IsStatic || !eventSymbol.IsAbstract)) ||
            eventSymbol.IsExtern)
        {
            reason = "only abstract instance interface declarations and source-defined class accessors are supported.";
            return false;
        }

        if (eventSymbol.IsStatic && owner.IsGenericType)
        {
            reason = "static events on generic classes require separate runtime state for each closed type.";
            return false;
        }

        if (eventSymbol.DeclaringSyntaxReferences.Any(static reference =>
                reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: not null }))
        {
            reason = "field-like event initializers require delegate initialization in CLR declaration order.";
            return false;
        }

        // IEventSymbol is only produced for a delegate-typed C# event. Revalidating that language
        // invariant here would add an unreachable fallback rather than a product boundary.
        var invokeMethod = ((INamedTypeSymbol)eventSymbol.Type).DelegateInvokeMethod!;

        if (invokeMethod.Parameters.FirstOrDefault(static parameter => parameter.RefKind != RefKind.None) is { } byRef)
        {
            var modifier = byRef.RefKind switch
            {
                RefKind.Out => "out",
                RefKind.In => "in",
                RefKind.RefReadOnlyParameter => "ref readonly",
                _ => "ref"
            };
            reason = $"delegate Invoke signatures with by-reference parameters ('{modifier}' parameter '{byRef.Name}') require the same argument location across handlers, including when a handler throws. Use a shared state object if handlers need to exchange updates.";
            return false;
        }

        if (invokeMethod.ReturnsByRef || invokeMethod.ReturnsByRefReadonly)
        {
            var modifier = invokeMethod.ReturnsByRefReadonly ? "ref readonly" : "ref";
            reason = $"delegate Invoke signatures with by-reference returns ('{modifier}') must return the last handler's storage location. Use a delegate returning a value if the caller only reads the result.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public static IMethodSymbol GetInvokeMethod(IEventSymbol eventSymbol)
    {
        if (!IsSupportedEvent(eventSymbol, out var reason))
        {
            throw new SymbolTransformationException(eventSymbol.Kind,
                $"Jazor event '{eventSymbol.Name}' cannot lower: {reason}",
                eventSymbol.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None);
        }

        return ((INamedTypeSymbol)eventSymbol.Type).DelegateInvokeMethod!;
    }

    public static string GetStorageName(IEventSymbol eventSymbol)
        => "$event_store_" + GetStableSuffix(eventSymbol);

    public static string GetAddMethodName(IEventSymbol eventSymbol)
        => "$event_add_" + GetStableSuffix(GetAccessorSlot(eventSymbol));

    public static string GetRemoveMethodName(IEventSymbol eventSymbol)
        => "$event_remove_" + GetStableSuffix(GetAccessorSlot(eventSymbol));

    public static string GetSnapshotMethodName(IEventSymbol eventSymbol)
        => "$event_snapshot_" + GetStableSuffix(eventSymbol);

    public static IEventSymbol GetAccessorSlot(IEventSymbol symbol)
    {
        while (symbol.OverriddenEvent is { } overridden)
            symbol = overridden;

        return symbol.ExplicitInterfaceImplementations.FirstOrDefault() ?? symbol;
    }

    private static string GetStableSuffix(IEventSymbol eventSymbol)
        => Format.HashName(eventSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)).TrimStart('_');
}
