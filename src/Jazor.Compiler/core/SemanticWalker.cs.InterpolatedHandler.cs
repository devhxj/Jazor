// File: SemanticWalker.cs.InterpolatedHandler.cs
// Purpose: Preserves Roslyn's bound interpolation handler construction and conditional append protocol.
using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Globalization;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    private sealed record HandlerBody(IInterpolatedStringHandlerCreationOperation Operation, Identifier Instance, Identifier? Validity);
    private sealed record HandlerDependencies(IInvocationOperation Invocation, Dictionary<int, Identifier> Arguments, Identifier? Receiver);

    private HandlerBody? _handlerBody;
    private HandlerDependencies? _handlerDependencies;

    public override Node? VisitInterpolatedStringHandlerCreation(
        IInterpolatedStringHandlerCreationOperation operation, SenseArgument argument)
    {
        if (operation.HandlerCreation is not IObjectCreationOperation creation ||
            creation.Type is not INamedTypeSymbol { IsRecord: false } type ||
            (type.TypeKind != TypeKind.Class && !StatelessSourceHandler.CanLower(type)) ||
            !TryGetCurrentModuleDeclaredName(type, out _))
            return RejectHandler(operation, "Use a source class or a stateless source struct captured by the Jazor module.");

        var conversion = operation.Parent;
        while (conversion is IConversionOperation)
            conversion = conversion.Parent;
        if (conversion is IArgumentOperation { Parameter.RefKind: not RefKind.None })
            return RejectHandler(operation, "The receiving parameter must pass the handler by value.");

        var instance = CreateHandlerTemporary(operation, argument, "instance");
        var validity = operation.HandlerCreationHasSuccessParameter
            ? CreateHandlerTemporary(operation, argument, "validity")
            : null;

        var previous = _handlerBody;
        _handlerBody = new(operation, instance, validity);
        try
        {
            // Keep construction, appends and result in the current expression. Interpolation
            // holes can suspend or throw, and a false result must suppress all remaining holes.
            var construct = new AssignmentExpression(Operator.Assignment, instance, Translate<Expression>(creation, argument));
            var appends = new List<Expression>();
            LowerHandlerContent(operation.Content, argument, appends);
            if (appends.Count == 0)
                return new SequenceExpression(NodeList.From<Expression>(construct, instance));

            Expression appendChain;
            if (operation.HandlerAppendCallsReturnBool)
            {
                appendChain = appends[0];
                for (var index = 1; index < appends.Count; index++)
                    appendChain = new LogicalExpression(Operator.LogicalAnd, appendChain, appends[index]);
            }
            else
            {
                appendChain = appends.Count == 1 ? appends[0] : new SequenceExpression(NodeList.From(appends));
            }

            if (validity is not null)
                appendChain = new LogicalExpression(Operator.LogicalAnd, validity, appendChain);

            return new SequenceExpression(NodeList.From<Expression>(construct, appendChain, instance));
        }
        finally
        {
            _handlerBody = previous;
        }
    }

    private void LowerHandlerContent(IOperation content, SenseArgument argument, List<Expression> appends)
    {
        if (content is IInterpolatedStringAdditionOperation addition)
        {
            LowerHandlerContent(addition.Left, argument, appends);
            LowerHandlerContent(addition.Right, argument, appends);
            return;
        }

        foreach (var part in ((IInterpolatedStringOperation)content).Parts)
            appends.Add(Translate<Expression>(((IInterpolatedStringAppendOperation)part).AppendCall, argument));
    }

    public override Node? VisitInterpolatedStringHandlerArgumentPlaceholder(
        IInterpolatedStringHandlerArgumentPlaceholderOperation operation, SenseArgument argument)
    {
        if (_handlerBody is not { } handler || !BelongsToHandler(operation, handler.Operation))
            return HandleTransformationFailure<Node>(operation, "Interpolated string handler argument placeholder operations are not supported outside their bound handler conversion.");

        // An outer invocation's captures may still be live while lowering a nested
        // constructor or indexer argument. Only use the captures for this handler's call.
        if (_handlerDependencies is { } dependencies &&
            ReferenceEquals(handler.Operation.Parent?.Parent, dependencies.Invocation))
        {
            // CreateHandlerDependencies validates and reserves each bound capture.
            switch (operation.PlaceholderKind)
            {
                case InterpolatedStringArgumentPlaceholderKind.CallsiteReceiver:
                    return dependencies.Receiver!;
                case InterpolatedStringArgumentPlaceholderKind.CallsiteArgument:
                    return dependencies.Arguments[operation.ArgumentIndex];
            }
        }

        return RejectHandler(handler.Operation, "Receiver and argument dependencies require an ordinary method invocation.");
    }

    private HandlerDependencies? CreateHandlerDependencies(IInvocationOperation operation, SenseArgument argument)
    {
        var arguments = new Dictionary<int, Identifier>();
        Identifier? receiver = null;
        foreach (var source in operation.Arguments)
        {
            if (source.Value is not IInterpolatedStringHandlerCreationOperation handler)
                continue;

            foreach (var placeholder in handler.HandlerCreation.Descendants().OfType<IInterpolatedStringHandlerArgumentPlaceholderOperation>())
            {
                if (placeholder.PlaceholderKind == InterpolatedStringArgumentPlaceholderKind.CallsiteReceiver)
                {
                    // A base call must keep its original super dispatch. Other receiver shapes
                    // are stabilized at the original callee position, before any argument.
                    if (operation.Instance is null || IsBaseInstanceReference(operation.Instance) ||
                        operation.Instance is IConditionalAccessInstanceOperation)
                        return RejectHandler<HandlerDependencies>(handler, "This invocation cannot supply a handler receiver dependency.");
                    receiver ??= CreateHandlerTemporary(operation, argument, "receiver");
                }
                else if (placeholder.PlaceholderKind == InterpolatedStringArgumentPlaceholderKind.CallsiteArgument)
                {
                    var index = placeholder.ArgumentIndex;
                    if (operation.Arguments[index].Parameter!.RefKind != RefKind.None)
                        return RejectHandler<HandlerDependencies>(handler, "Handler argument dependencies must be passed by value.");
                    if (!arguments.ContainsKey(index))
                        arguments.Add(index, CreateHandlerTemporary(operation, argument,
                            "argument-" + index.ToString(CultureInfo.InvariantCulture)));
                }
            }
        }

        return arguments.Count == 0 && receiver is null ? null : new(operation, arguments, receiver);
    }

    private static LoweredBoundArgument CaptureHandlerArgument(HandlerDependencies? dependencies, int index, LoweredBoundArgument argument)
        => dependencies is not null && dependencies.Arguments.TryGetValue(index, out var target)
            ? argument with { Value = new AssignmentExpression(Operator.Assignment, target, argument.Value) }
            : argument;

    private Identifier CreateHandlerTemporary(IOperation operation, SenseArgument argument, string slot)
    {
        var identifier = new Identifier(AllocateUniqueName(operation, argument, LoweringSite.InterpolatedHandler(slot)));
        argument.AddVarDeclarator(new VariableDeclarator(identifier, null), _recursionDepth);
        return identifier;
    }

    private static bool BelongsToHandler(IOperation operation, IInterpolatedStringHandlerCreationOperation handler)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is IInterpolatedStringHandlerCreationOperation)
                return ReferenceEquals(parent, handler);
        return false;
    }

    private Node RejectHandler(IInterpolatedStringHandlerCreationOperation operation, string reason)
        => RejectHandler<Node>(operation, reason);

    private T RejectHandler<T>(IInterpolatedStringHandlerCreationOperation operation, string reason)
        => HandleTransformationFailure<T>(operation, "Interpolated string handler creation operations are not supported for this shape. " + reason);
}
