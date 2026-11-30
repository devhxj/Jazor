// File: SemanticWalker.cs.Argument.cs
// Purpose: Lowers bound invocation and constructor arguments into JavaScript call positions.
// 保留 C# 源码求值顺序、具名参数槽位重排与 ref/out 回写目标单次物化。
using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace Jazor.Compiler;

/// <summary>
/// 提供按 Roslyn 已绑定形参重组调用实参的通用 lowering。
/// </summary>
/// <remarks>
/// C# 具名实参仍按源码书写顺序求值，但最终进入由 <see cref="IArgumentOperation.Parameter"/>
/// 指定的形参槽位。JavaScript 没有具名调用语法，因此重排时必须先在第一个实参位置缓存
/// 全部源码实参，再按形参顺序消费缓存，不能直接排序 AST 而改变副作用顺序。
/// <para/>
/// 例如 <c>M(second: Next(), first: Read())</c> 必须先执行 <c>Next()</c>、再执行
/// <c>Read()</c>，但 JavaScript 调用仍必须成为 <c>M(firstValue, secondValue)</c>。
/// 本文件同时承载 <c>ref/out</c> 调用端协议：callee 返回回写值，caller 只对已经物化的
/// JavaScript location 写回，避免再次计算数组下标、属性 receiver 等可能有副作用的目标。
/// </remarks>
public partial class SemanticWalker
{
    private sealed record LoweredBoundArgument(
        IArgumentOperation Operation,
        Expression Value,
        Expression? WriteBackTarget);

    internal List<Expression> LowerConstructorInitializerArguments(IInvocationOperation initializer, SenseArgument context)
    {
        var scope = EnsureScopeContext(initializer, context);
        return LowerConstructorArguments(initializer, initializer.Arguments, scope)
            .Select(static item => item.Value).ToList();
    }

    private IReadOnlyList<LoweredBoundArgument> LowerConstructorArguments(
        IOperation owner, IReadOnlyList<IArgumentOperation> arguments, SenseArgument context)
    {
        var lowered = new List<LoweredBoundArgument>(arguments.Count);
        var lastSupplied = GetLastSuppliedParameterOrdinal(arguments);
        var constructor = owner is IInvocationOperation initializer
            ? initializer.TargetMethod
            : ((IObjectCreationOperation)owner).Constructor!;
        var usesSelector = ShouldEmitMemberConstructorSelector(constructor);
        foreach (var argument in arguments)
        {
            if (argument.ArgumentKind == ArgumentKind.DefaultValue && argument.Parameter!.Ordinal > lastSupplied)
                continue;

            var refKind = argument.Parameter!.RefKind;
            if ((usesSelector || owner is IInvocationOperation) && refKind is RefKind.Ref or RefKind.Out ||
                usesSelector && refKind == RefKind.In)
            {
                var reference = argument.Parameter.RefKind == RefKind.In && !IsReadonlyConstructorLocation(argument)
                    ? CreateConstructorTemporary(LowerBoundArgument(owner, argument, context).Value)
                    : LowerConstructorReference(argument, context, writable: refKind != RefKind.In);
                lowered.Add(new LoweredBoundArgument(argument, reference, null));
                continue;
            }

            lowered.Add(LowerBoundArgument(owner, argument, context, LowerOmittedHostArgument(argument)));
        }
        return CanonicalizeBoundArguments(owner, lowered, context);
    }

    private Expression LowerConstructorReference(IArgumentOperation argument, SenseArgument context, bool writable)
    {
        var target = UnwrapImplicitConversions(argument.Value);
        while (target is IParenthesizedOperation parenthesized)
            target = UnwrapImplicitConversions(parenthesized.Operand);
        switch (target)
        {
            case IDiscardOperation:
                return new ObjectExpression(NodeList.Empty<Node>());
            case IParameterReferenceOperation parameter:
                return CreateConstructorReference(Translate<Expression>(parameter, context), writable);
            case IDeclarationExpressionOperation declaration:
                return CreateConstructorReference(Translate<Expression>(declaration, context.With(Sense.OutParameter)), writable);
            case ILocalReferenceOperation { Local.RefKind: RefKind.None } local:
                return CreateConstructorReference(Translate<Expression>(local, context), writable);
            case IFieldReferenceOperation field when field.Instance?.Type?.IsValueType != true:
                if (writable)
                    RejectImportedFieldWrite(field, context);
                var fieldLocation = Translate<Expression>(field, context);
                return fieldLocation is MemberExpression fieldMember
                    ? CaptureConstructorMemberReference(fieldMember, writable, checkArrayBounds: false)
                    : CreateConstructorReference(fieldLocation, writable);
            case IArrayElementReferenceOperation element:
                var initializations = new List<Expression>();
                var arrayLocation = BuildArrayElementMutationTarget(
                    element, context, initializations, cacheForRepeatedReadWrite: true);
                var reference = CaptureConstructorMemberReference((MemberExpression)arrayLocation, writable, checkArrayBounds: true);
                if (initializations.Count == 0)
                    return reference;
                initializations.Add(reference);
                return new SequenceExpression(NodeList.From(initializations));
        }

        return HandleTransformationFailure<Expression>(argument,
            "This constructor reference argument requires a supported live location. Pass a local, parameter, field or array element.");
    }

    private static Expression CaptureConstructorMemberReference(MemberExpression member, bool writable, bool checkArrayBounds)
    {
        var receiver = new Identifier("$receiver");
        var key = new Identifier("$key");
        var access = new MemberExpression(receiver, member.Computed ? key : member.Property,
            member.Computed, optional: false);
        var parameters = member.Computed
            ? NodeList.From<Node>(receiver, key)
            : NodeList.From<Node>(receiver);
        var arguments = member.Computed
            ? NodeList.From<Expression>((Expression)member.Object, (Expression)member.Property)
            : NodeList.From<Expression>((Expression)member.Object);
        // A managed reference validates its address during argument evaluation, before
        // later arguments and even when the constructor never reads or writes this location.
        var statements = new List<Statement>
        {
            new IfStatement(
                new NonLogicalBinaryExpression(Operator.Equality, receiver, new NullLiteral("null")),
                new ThrowStatement(new NewExpression(new Identifier("TypeError"),
                    NodeList.From<Expression>(CreateStringLiteral("Cannot take a reference through a null receiver.")))),
                null)
        };
        if (checkArrayBounds)
        {
            var length = new MemberExpression(receiver, new Identifier("length"), computed: false, optional: false);
            statements.Add(new IfStatement(
                new LogicalExpression(Operator.LogicalOr,
                    new NonLogicalBinaryExpression(Operator.LessThan, key, new NumericLiteral(0, "0")),
                    new NonLogicalBinaryExpression(Operator.GreaterThanOrEqual, key, length)),
                new ThrowStatement(new NewExpression(new Identifier("RangeError"),
                    NodeList.From<Expression>(CreateStringLiteral("Array index is outside the bounds of the array.")))),
                null));
        }

        statements.Add(new ReturnStatement(CreateConstructorReference(access, writable)));
        return new CallExpression(
            new ArrowFunctionExpression(parameters, new FunctionBody(NodeList.From(statements), strict: true),
                expression: false, async: false),
            arguments, optional: false);
    }

    internal static ObjectExpression CreateConstructorTemporary(Expression value)
        => new(NodeList.From<Node>(new ObjectProperty(
            PropertyKind.Init, new Identifier("value"), value, computed: false, shorthand: false, method: false)));

    private static ObjectExpression CreateConstructorReference(Expression target, bool writable)
    {
        // Accessors preserve aliasing and writes before throws without replacing the constructed
        // instance. Each argument captures the original binding rather than a copied value.
        var value = new Identifier("$value");
        var getter = new FunctionExpression(null, NodeList.Empty<Node>(),
            new FunctionBody(NodeList.From<Statement>(new ReturnStatement(target)), strict: true),
            generator: false, async: false);
        var getProperty = new ObjectProperty(PropertyKind.Get, new Identifier("value"), getter,
            computed: false, shorthand: false, method: false);
        if (!writable)
            return new ObjectExpression(NodeList.From<Node>(getProperty));

        var setter = new FunctionExpression(null, NodeList.From<Node>(value),
            new FunctionBody(NodeList.From<Statement>(new NonSpecialExpressionStatement(
                new AssignmentExpression(Operator.Assignment, target, value))), strict: true),
            generator: false, async: false);
        return new ObjectExpression(NodeList.From<Node>(
            getProperty,
            new ObjectProperty(PropertyKind.Set, new Identifier("value"), setter, computed: false, shorthand: false, method: false)));
    }

    private static bool IsReadonlyConstructorLocation(IArgumentOperation argument)
    {
        if (argument.Syntax is Microsoft.CodeAnalysis.CSharp.Syntax.ArgumentSyntax syntax &&
            syntax.RefKindKeyword.IsKind(SyntaxKind.InKeyword))
            return true;

        // Omitted in syntax can still refer to existing storage. A non-identity
        // conversion creates a temporary, while parentheses preserve the location.
        var value = argument.Value;
        while (true)
        {
            switch (value)
            {
                case IParenthesizedOperation parenthesized:
                    value = parenthesized.Operand;
                    continue;
                case IConversionOperation conversion when conversion.Conversion.IsIdentity:
                    value = conversion.Operand;
                    continue;
                default:
                    return value is ILocalReferenceOperation { Local.IsConst: false } or
                        IParameterReferenceOperation or IFieldReferenceOperation { Field.IsConst: false } or
                        IArrayElementReferenceOperation or IInstanceReferenceOperation or
                        IPropertyReferenceOperation { Property.ReturnsByRef: true } or
                        IPropertyReferenceOperation { Property.ReturnsByRefReadonly: true } or
                        IInvocationOperation { TargetMethod.ReturnsByRef: true } or
                        IInvocationOperation { TargetMethod.ReturnsByRefReadonly: true };
            }
        }
    }

    private LoweredBoundArgument LowerBoundArgument(
        IOperation ownerOperation,
        IArgumentOperation operation,
        SenseArgument argument,
        Expression? rewrittenValue = null)
    {
        var parameter = operation.Parameter!;
        var refKind = parameter.RefKind;
        var argumentContext = refKind is RefKind.Out
            ? argument.With(Sense.OutParameter)
            : argument;

        if (refKind is not (RefKind.Ref or RefKind.Out))
        {
            if (PropertyPathSelector.IsPathParameter(parameter))
            {
                var error = PropertyPathSelector.Read(operation, out var path);
                if (error is not null)
                    return HandleTransformationFailure<LoweredBoundArgument>(operation.Value, error);
                rewrittenValue = new StringLiteral(path, SymbolDisplay.FormatLiteral(path, true));
            }
            var value = rewrittenValue ?? TranslateTupleForTarget(operation.Value, parameter.Type, argumentContext);
            return new LoweredBoundArgument(operation, AdaptArgument(parameter, value), null);
        }

        if (operation.Value is IDiscardOperation)
        {
            // `out _` has no caller-visible storage. Its callee slot still exists, but C# does
            // not read an incoming value before the callee assigns it.
            // `out _` 没有回写目标；传入 undefined 仅用于保留 callee 参数位置，并不表示
            // C# 会读取该值。
            return new LoweredBoundArgument(operation, CreateUndefined(), null);
        }

        // The handler's compiler-generated out bool has a synthetic local writeback target.
        if (operation.Value is IInterpolatedStringHandlerArgumentPlaceholderOperation
            { PlaceholderKind: InterpolatedStringArgumentPlaceholderKind.TrailingValidityArgument } validity &&
            _handlerBody is { Validity: { } result } handler && BelongsToHandler(validity, handler.Operation))
            return new LoweredBoundArgument(operation, CreateUndefined(), result);

        // The caller writes each ref/out result back after the invocation.
        var target = UnwrapImplicitConversions(operation.Value);
        RejectImportedFieldWrite(target, argument);
        List<Expression> initializations;
        Expression writeBackTarget;
        if (rewrittenValue is null && target is IArrayElementReferenceOperation arrayElement)
        {
            // Array locations may contain a side-effecting receiver, index, from-end offset, or
            // intermediate dimension. Reuse the mutation-target lowering so the call read and
            // protocol write-back share one materialized JavaScript location.
            initializations = [];
            writeBackTarget = BuildArrayElementMutationTarget(
                arrayElement,
                argument,
                initializations,
                cacheForRepeatedReadWrite: true);
        }
        else
        {
            var translatedValue = rewrittenValue ?? TranslateTupleForTarget(
                operation.Value,
                parameter.Type,
                argumentContext);
            initializations = [];
            writeBackTarget = PrepareRepeatedReadWriteTarget(
                translatedValue,
                ownerOperation,
                argument,
                initializations);
        }

        if (!IsRefOutWriteBackTarget(writeBackTarget))
        {
            return HandleTransformationFailure<LoweredBoundArgument>(
                operation.Value,
                $"ref/out argument for '{parameter.Name}' requires an assignable JavaScript location after lowering. " +
                "Expose a writable field, array element, or ref-return member with a direct JavaScript location.");
        }

        var callValue = refKind == RefKind.Out
            ? CreateOutArgumentValue(initializations)
            : CreateRefArgumentValue(initializations, writeBackTarget);
        return new LoweredBoundArgument(operation, callValue, writeBackTarget);
    }

    private static bool HasOptionalCallback(IParameterSymbol parameter) =>
        Util.HasAttribute(parameter, "ECMAScript.ECMAScriptOptionalCallbackAttribute");

    private static bool HasRestCallback(IParameterSymbol parameter) =>
        Util.HasAttribute(parameter, "ECMAScript.ECMAScriptRestCallbackAttribute");

    private static bool NeedsArgumentAdapter(IParameterSymbol parameter) =>
        Util.HasOptionalRead(parameter) || HasOptionalCallback(parameter) || HasRestCallback(parameter);

    private static Expression AdaptArgument(IParameterSymbol parameter, Expression value)
    {
        if (Util.HasOptionalRead(parameter))
            return new LogicalExpression(Operator.NullishCoalescing, value, CreateUndefined());
        if (HasRestCallback(parameter))
            return AdaptRestCallback(value);
        if (!HasOptionalCallback(parameter))
            return value;

        var callback = new Identifier("$callback");
        var incoming = new Identifier("$value");
        var read = new LogicalExpression(Operator.NullishCoalescing, incoming, Null);
        var invoke = new CallExpression(callback, NodeList.From<Expression>(read), optional: false);
        var written = new LogicalExpression(Operator.NullishCoalescing, invoke,
            new NonUpdateUnaryExpression(Operator.Void, new NumericLiteral(0, "0")));
        var adapter = new ArrowFunctionExpression(NodeList.From<Node>(incoming), written, expression: true, async: false);
        return CaptureCallback(value, callback, adapter);
    }

    private static Expression AdaptRestCallback(Expression value)
    {
        var callback = new Identifier("$callback");
        var name = new Identifier("$name");
        var args = new Identifier("$args");
        var item = new Identifier("$value");
        var normalize = new ArrowFunctionExpression(NodeList.From<Node>(item),
            new LogicalExpression(Operator.NullishCoalescing, item, Null), expression: true, async: false);
        var map = new MemberExpression(args, new Identifier("map"), computed: false, optional: false);
        var normalizedArgs = new CallExpression(map, NodeList.From<Expression>(normalize), optional: false);
        var invoke = new CallExpression(callback, NodeList.From<Expression>(name, normalizedArgs), optional: false);
        var adapter = new ArrowFunctionExpression(NodeList.From<Node>(name, new RestElement(args)),
            invoke, expression: true, async: false);
        return CaptureCallback(value, callback, adapter);
    }

    private static Expression CaptureCallback(Expression value, Identifier callback, ArrowFunctionExpression adapter)
    {
        // Evaluate the supplied delegate at the original argument position. The host
        // may retain the adapter and invoke it multiple times.
        var capture = new ArrowFunctionExpression(NodeList.From<Node>(callback), adapter, expression: true, async: false);
        return new CallExpression(capture, NodeList.From(value), optional: false);
    }

    private static bool IsRefOutWriteBackTarget(Expression expression)
        => expression is Identifier or MemberExpression { Optional: false };

    private static Expression CreateRefArgumentValue(
        IReadOnlyList<Expression> initializations,
        Expression writeBackTarget)
    {
        if (initializations.Count == 0)
            return writeBackTarget;

        var expressions = new List<Expression>(initializations.Count + 1);
        expressions.AddRange(initializations);
        expressions.Add(writeBackTarget);
        return new SequenceExpression(NodeList.From(expressions));
    }

    private static Expression CreateOutArgumentValue(IReadOnlyList<Expression> initializations)
    {
        if (initializations.Count == 0)
            return CreateUndefined();

        var expressions = new List<Expression>(initializations.Count + 1);
        expressions.AddRange(initializations);
        expressions.Add(CreateUndefined());
        return new SequenceExpression(NodeList.From(expressions));
    }

    private static Expression CreateUndefined()
        => new Identifier("undefined");

    private static bool RequiresBoundArgumentCanonicalization(IReadOnlyList<IArgumentOperation> arguments)
    {
        var lastOrdinal = -1;
        foreach (var argument in arguments)
        {
            var ordinal = argument.Parameter!.Ordinal;
            if (ordinal < lastOrdinal)
                return true;

            lastOrdinal = ordinal;
        }

        return false;
    }

    private static bool RequiresBoundArgumentCanonicalization(IReadOnlyList<LoweredBoundArgument> arguments)
    {
        var lastOrdinal = -1;
        foreach (var argument in arguments)
        {
            var ordinal = argument.Operation.Parameter!.Ordinal;
            if (ordinal < lastOrdinal)
                return true;

            lastOrdinal = ordinal;
        }

        return false;
    }

    private static int GetLastSuppliedParameterOrdinal(IReadOnlyList<IArgumentOperation> arguments)
    {
        var lastOrdinal = -1;
        foreach (var argument in arguments)
        {
            if (argument.ArgumentKind != ArgumentKind.DefaultValue)
                lastOrdinal = Math.Max(lastOrdinal, argument.Parameter!.Ordinal);
        }

        return lastOrdinal;
    }

    private IReadOnlyList<LoweredBoundArgument> CanonicalizeBoundArguments(
        IOperation ownerOperation,
        IReadOnlyList<LoweredBoundArgument> arguments,
        SenseArgument argument)
    {
        if (arguments.Count <= 1 || !RequiresBoundArgumentCanonicalization(arguments))
            return arguments;

        var evaluations = new List<Expression>(arguments.Count + 1);
        var cached = new List<(LoweredBoundArgument Argument, int SourceIndex)>(arguments.Count);
        for (var sourceIndex = 0; sourceIndex < arguments.Count; sourceIndex++)
        {
            var source = arguments[sourceIndex];
            var parameter = source.Operation.Parameter!;
            var temporary = new Identifier(AllocateUniqueName(
                ownerOperation,
                argument,
                LoweringSite.BoundArgumentTemp(parameter.Ordinal, sourceIndex)));
            argument.AddVarDeclarator(new VariableDeclarator(temporary, null), _recursionDepth);
            evaluations.Add(new AssignmentExpression(Operator.Assignment, temporary, source.Value));
            cached.Add((source with { Value = temporary }, sourceIndex));
        }

        var ordered = cached
            .OrderBy(static item => item.Argument.Operation.Parameter!.Ordinal)
            .ThenBy(static item => item.SourceIndex)
            .Select(static item => item.Argument)
            .ToList();

        // The callee (including an instance receiver) is evaluated before its first argument.
        // Put the source-order assignments in the first emitted argument so `receiver` still
        // runs first, then each source argument runs once, and only then the reordered values
        // reach the callee. Nesting this SequenceExpression avoids an IIFE while preserving
        // C# evaluation order. 将缓存嵌入首个实参是刻意的顺序约束，不能改成调用前的普通语句。
        evaluations.Add(ordered[0].Value);
        ordered[0] = ordered[0] with
        {
            Value = new SequenceExpression(NodeList.From(evaluations))
        };

        return ordered;
    }
}
