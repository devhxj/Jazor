// File: SemanticWalker.cs.Event.cs
// Purpose: Lowers supported event add/remove and invocation operations through EventLowering.
// 事件语义走明确 runtime seam；没有映射的 CLR event 场景必须保持不支持而非猜测 JavaScript 行为。
using Acornima;
using Acornima.Ast;
using ECMAScript.Contract;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

/// <summary>
/// Lowers source-declared field-like events through the member-class multicast protocol.
/// </summary>
/// <remarks>
/// An event is never emitted as an ordinary writable JS property. The runtime class owns a private
/// invocation list and exposes generated add/remove/snapshot helpers. A snapshot is essential:
/// C# captures an invocation list before handler execution, so subscription changes made by one
/// handler cannot alter the remainder of that raise.
/// </remarks>
public sealed partial class SemanticWalker
{
    private readonly record struct EventHandlerBinding(
        Expression Callback,
        Expression Receiver,
        bool CallbackUsesReceiver,
        bool Computed = false);

    // apply() must give an unbound function the same this as a bare ESM call.
    // void 0 also keeps direct method groups and saved delegates on the same removal key.
    private static Expression UnboundEventReceiver => new NonUpdateUnaryExpression(Operator.Void, new NumericLiteral(0, "0"));

    public override Node? VisitEventReference(IEventReferenceOperation operation, SenseArgument argument)
    {
        if (Host?.RewriteEventReference(operation, argument) is Expression hostExpression)
            return WithOriginIfMissing(hostExpression, operation);

        if (!TryValidateEventProtocol(operation.Event, out var failure))
            return HandleTransformationFailure<Node>(operation, failure);

        if (!EventLowering.HasFieldLikeStorage(operation.Event))
            return HandleTransformationFailure<Node>(operation, "Only field-like events provide an invocation-list snapshot.");

        var name = EventLowering.GetSnapshotMethodName(operation.Event);
        var accessor = BuildEventAccessor(operation, name, argument);

        return WithOriginIfMissing(
            CreateEventProtocolCall(accessor),
            operation);
    }

    public override Node? VisitEventAssignment(IEventAssignmentOperation operation, SenseArgument argument)
    {
        if (Host?.RewriteEventAssignment(operation, argument) is Expression hostExpression)
            return WithOriginIfMissing(hostExpression, operation);

        // Roslyn types EventReference as IOperation on the public interface, but valid event
        // assignments always bind that child as IEventReferenceOperation.
        var eventReference = (IEventReferenceOperation)operation.EventReference;

        if (!TryValidateEventProtocol(eventReference.Event, out var failure))
            return HandleTransformationFailure<Node>(operation, failure);

        var handler = BuildEventHandlerBinding(operation.HandlerValue, argument);
        var helperName = operation.Adds
            ? EventLowering.GetAddMethodName(eventReference.Event)
            : EventLowering.GetRemoveMethodName(eventReference.Event);

        // C# evaluates the event receiver before the handler expression and only dispatches the
        // accessor after both succeed. Nested IIFEs preserve that order and avoid duplicate reads
        // of a side-effecting method-group receiver without constructing JavaScript source text.
        var accessor = BuildEventAccessor(eventReference, helperName, argument);
        var lowered = eventReference.Instance is null || IsBaseInstanceReference(eventReference.Instance)
            ? BuildEventAssignmentAfterTarget(accessor, handler)
            : JavaScriptAstFactory.CreateSingleEvaluationArrowInvocation(
                [("$eventTarget", ((MemberExpression)accessor).Object)],
                eventTargets => BuildEventAssignmentAfterTarget(
                    BuildAliasedPropertyAccess(eventTargets[0], helperName, optional: false), handler));
        return WithOriginIfMissing(lowered, operation);
    }

    private Expression BuildEventAssignmentAfterTarget(
        Expression accessor,
        EventHandlerBinding handler)
    {
        if (handler.CallbackUsesReceiver)
        {
            return JavaScriptAstFactory.CreateSingleEvaluationArrowInvocation(
                [("$eventHandlerTarget", handler.Receiver)],
                handlerTargets => BuildEventAssignmentAfterTarget(accessor, new EventHandlerBinding(
                    new MemberExpression(handlerTargets[0], handler.Callback, handler.Computed, optional: false),
                    handlerTargets[0],
                    CallbackUsesReceiver: false)));
        }

        return JavaScriptAstFactory.CreateSingleEvaluationArrowInvocation(
            [
                ("$eventHandler", handler.Callback),
                ("$eventHandlerTarget", handler.Receiver)
            ],
            handlerValues => CreateEventProtocolCall(
                accessor,
                handlerValues[0],
                handlerValues[1]));
    }

    private EventHandlerBinding BuildEventHandlerBinding(IOperation operation, SenseArgument argument)
    {
        var value = UnwrapEventHandlerValue(operation);
        if (value is not IMethodReferenceOperation methodReference)
        {
            return new EventHandlerBinding(
                Translate<Expression>(operation, argument),
                UnboundEventReceiver,
                CallbackUsesReceiver: false);
        }

        if (methodReference.Method.MethodKind == MethodKind.LocalFunction)
        {
            // Capturing local functions are lexical declarations, but Roslyn still provides their
            // containing instance as the delegate target. Keep it as the invocation receiver so
            // snapshot apply() preserves the original this and -= can compare the same pair.
            var localReceiver = methodReference.Method.IsStatic || methodReference.Instance is null
                ? UnboundEventReceiver
                : Translate<Expression>(methodReference.Instance, argument);

            return new EventHandlerBinding(
                new Identifier(GetJavaScriptBindingName(methodReference.Method)),
                localReceiver,
                CallbackUsesReceiver: false);
        }

        // Both += and -= need the original function AND its owner. A bound function
        // or forwarding adapter created separately at each site cannot match on removal.
        if (methodReference.Method.IsExtern && HasEcmascriptSupportMarker(methodReference.Method))
            return BuildHostEventHandlerBinding(methodReference, argument);

        // Event handlers bind the receiver and callback separately, bypassing VisitMethodReference.
        RejectErasedRecordInstanceMethod(methodReference);
        if (!IsModuleDeclaredEventHandlerMethod(methodReference.Method))
        {
            return HandleTransformationFailure<EventHandlerBinding>(
                methodReference,
                $"{(methodReference.Method.IsStatic ? "Static" : "Instance")} method-group handler '{methodReference.Method.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)}' is outside the compiler-owned event protocol. Store a forwarding lambda in one delegate and reuse it for subscription and removal.");
        }

        if (methodReference.Method.IsStatic)
            return new EventHandlerBinding(Translate<Expression>(methodReference, argument), UnboundEventReceiver, CallbackUsesReceiver: false);

        // A non-static IMethodReferenceOperation always has a bound receiver.
        var instance = methodReference.Instance!;
        var methodName = GetCurrentModuleDeclaredOrConfigName(methodReference.Method);
        if (IsBaseInstanceReference(instance))
        {
            return new EventHandlerBinding(
                new MemberExpression(new Super(), new Identifier(methodName), computed: false, optional: false),
                new ThisExpression(),
                CallbackUsesReceiver: false);
        }

        var methodReceiver = Translate<Expression>(instance, argument);

        return new EventHandlerBinding(
            new Identifier(methodName),
            methodReceiver,
            CallbackUsesReceiver: true);
    }

    private EventHandlerBinding BuildHostEventHandlerBinding(IMethodReferenceOperation reference, SenseArgument argument)
    {
        var method = reference.Method;
        var hasMapping = TryGetWhiteListValue(WhiteList.Members, method, out _, out var mapping);
        if (TryGetEcmascriptInlineTemplate(method, out _) || ReadFixedArguments(method).Length != 0 ||
            method.Parameters.Any(NeedsArgumentAdapter) || Util.HasOptionalRead(method) ||
            method.Parameters.Any(PropertyPathSelector.IsPathParameter) || IsPartialRecordRead(method) ||
            method.Parameters.Any(p => p.IsParams && !HasPreserveAttribute(p)) ||
            GetBoundExtensionMethodReferenceReceiver(reference) is not null ||
            TryGetWhiteListValue(_whiteListCompiles, method, out _, out _) ||
            hasMapping && mapping.Op is not (Op.Alias or Op.Allowed))
            return HandleTransformationFailure<EventHandlerBinding>(reference,
                $"Host method '{method.Name}' requires a call adapter. Store a forwarding lambda in one delegate and reuse it for subscription and removal.");

        var hostType = GetRuntimeMemberHostType(reference, method, reference.Instance?.Type);
        RejectUnsupportedNativeMapSetEqualityBoundaryIfNeeded(reference, hostType, "event handler");
        var name = hasMapping && mapping.Op == Op.Alias ? mapping.Value! : GetCurrentModuleDeclaredOrConfigName(method);
        var callee = method.IsStatic
            ? NormalizeRuntimeReceiverHostCallee(BuildStaticMethodReferenceCallee(reference, name, argument, hostType), method)
            : BuildAliasedPropertyAccess(Translate<Expression>(reference.Instance!, argument), name, optional: false);
        return callee is MemberExpression member
            ? new EventHandlerBinding(member.Property, member.Object, CallbackUsesReceiver: true, Computed: member.Computed)
            : new EventHandlerBinding(callee, UnboundEventReceiver, CallbackUsesReceiver: false);
    }

    private Expression BuildEventDelegateValue(IOperation operation, SenseArgument argument)
    {
        var handler = BuildEventHandlerBinding(operation, argument);
        if (!handler.CallbackUsesReceiver)
            return EventDelegateProtocol.RestoreHandler(handler.Callback, handler.Receiver);

        return EventDelegateProtocol.BindMethodGroup(handler.Receiver, handler.Callback, handler.Computed);
    }

    private static IOperation UnwrapEventHandlerValue(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation conversion when conversion.IsImplicit && conversion.Conversion.IsReference:
                    operation = conversion.Operand;
                    continue;
                case IDelegateCreationOperation delegateCreation:
                    // A bound delegate creation exposes its lambda or method reference
                    // directly. Only the outer value can have a reference conversion.
                    return delegateCreation.Target;
                default:
                    return operation;
            }
        }
    }

    private bool TryValidateEventProtocol(IEventSymbol eventSymbol, out string failure)
    {
        if (!EventLowering.IsSupportedEvent(eventSymbol, out var reason))
        {
            failure = $"Event '{eventSymbol.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)}' cannot lower: {reason}";
            return false;
        }

        var owner = eventSymbol.ContainingType;
        if (!((owner.TypeKind == TypeKind.Interface || owner.IsStatic && owner.ContainingType is null) && IsCurrentModuleType(owner)) &&
            !TryGetCurrentModuleDeclaredName(owner, out _) &&
            !(eventSymbol.IsStatic && HasImportedEventOwner(eventSymbol)))
        {
            failure = $"Event '{eventSymbol.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)}' is not declared by a runtime class emitted in the current module.";
            return false;
        }

        failure = string.Empty;
        return true;
    }

    private bool IsModuleDeclaredEventHandlerMethod(IMethodSymbol method)
    {
        var owner = method.ContainingType;
        return _moduleDeclaredNames?.ContainsKey(method.OriginalDefinition) == true ||
            _moduleDeclaredNames?.ContainsKey(owner.OriginalDefinition) == true ||
            IsImportedModuleEventHandlerMethod(method);
    }

    private bool IsImportedModuleEventHandlerMethod(IMethodSymbol method)
    {
        var owner = method.ContainingType;
        var module = owner.ContainingType ?? owner;
        // The catalog identifies generated JavaScript methods whose callback identity survives
        // the import. An external host marker alone does not establish this source contract.
        return module.IsStatic && module.ContainingType is null &&
            (SymbolEqualityComparer.Default.Equals(module, owner) || HasGeneratedBaseBinding(owner)) &&
            method.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal &&
            !string.IsNullOrEmpty(GetModuleImportPath(module)) && UsesModuleCatalogImport(method);
    }

    private bool HasImportedEventOwner(IEventSymbol symbol)
    {
        var owner = symbol.ContainingType;
        return !string.IsNullOrEmpty(GetEffectiveModuleImportPath(owner)) && UsesModuleCatalogImport(symbol);
    }

    private Expression BuildEventAccessor(IEventReferenceOperation reference, string name, SenseArgument argument)
    {
        if (IsBaseInstanceReference(reference.Instance))
            return BuildAliasedPropertyAccess(new Super(), name, optional: false);
        if (reference.Instance is { } instance)
            return BuildAliasedPropertyAccess(Translate<Expression>(instance, argument), name, optional: false);

        var owner = reference.Event.ContainingType;
        if (owner.ContainingType is null && owner.IsStatic)
        {
            if (IsCurrentModuleType(owner))
                return new Identifier(name);
            return BindResolvedModuleImport(argument, reference.Event, GetModuleImportPath(owner)!, name);
        }

        return BuildAliasedPropertyAccess(BuildFullTypeName(owner, argument)!, name, optional: false);
    }

    private static CallExpression CreateEventProtocolCall(Expression accessor, params Expression[] arguments)
        => new(accessor, NodeList.From(arguments), optional: false);
}
