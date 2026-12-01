// File: SemanticWalker.cs.Loop.cs
// Purpose: Lowers C# loop and foreach operation forms into JavaScript control-flow AST.
// 循环 lowering 必须保留迭代变量生命周期、continue/break 目标与 enumerator 的求值顺序。
using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;

namespace Jazor.Compiler;

/// <summary>
/// 处理 for、foreach、while、do 等循环 operation 的 lowering。
/// </summary>
/// <remarks>
/// 循环转换必须保留初始化、条件、迭代和 body 的执行顺序，并正确处理 continue/break 的
/// 控制流目标。集合遍历只使用当前宿主已声明的可调用协议，不假设所有对象都天然可迭代。
/// </remarks>
public partial class SemanticWalker
{
	/// <summary>
	/// 处理 foreach 循环操作
	/// C# 示例：
	/// foreach (var item in collection) {
	///     Console.WriteLine(item);
	/// }
	/// 转换结果：for (let item of collection) { console.log(item); }
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitForEachLoop(IForEachLoopOperation operation, SenseArgument argument)
	{
		var sourcePattern = IsSourceForEachCollection(operation);
		if (sourcePattern && operation.Syntax is ForEachStatementSyntax { Type: RefTypeSyntax })
			return HandleTransformationFailure<Statement>(operation,
				"Source enumerator patterns require by-value Current and iteration variables.");

		var left = BuildForEachLoopBinding(operation, argument, out var bindings);
		var right = sourcePattern ? null : BuildForEachLoopCollection(operation, argument);
		var body = Translate<Statement>(operation.Body, argument);
		if (bindings is not null)
		{
			// Keep the bindings inside each iteration. A closure captures this iteration's
			// locals, and a throwing Deconstruct prevents entry into the authored body.
			bindings.Add(body);
			body = new NestedBlockStatement(NodeList.From(bindings));
		}

		if (sourcePattern)
			return LowerSourceForEach(operation, argument, (VariableDeclaration)left, body);

		return LabelDispatchTarget(operation, new ForOfStatement(left, right!, body, @await: operation.IsAsynchronous));
	}

	private bool IsSourceForEachCollection(IForEachLoopOperation operation)
		=> UnwrapImplicitConversions(operation.Collection).Type is
			INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } sourceType &&
			(sourceType.Locations.Any(location => location.IsInSource) || LibraryImports?.ContainsType(sourceType) == true) &&
			!Util.HasECMAScriptSupportMarker(sourceType);

	private Statement LowerSourceForEach(IForEachLoopOperation operation, SenseArgument argument,
		VariableDeclaration binding, Statement body)
	{
		var model = operation.SemanticModel!;
		var info = model.GetForEachStatementInfo((CommonForEachStatementSyntax)operation.Syntax);
		if (info.GetEnumeratorMethod is not { Parameters.Length: 0, IsStatic: false } getEnumerator ||
			getEnumerator.ReturnType is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsRecord: false } cursorType ||
			info.MoveNextMethod is not { Parameters.Length: 0 } moveNext ||
			info.CurrentProperty is not { ReturnsByRef: false, ReturnsByRefReadonly: false } current ||
			!IsSourceCursorMember(getEnumerator) || !IsSourceCursorMember(moveNext) || !IsSourceCursorMember(current) ||
			!info.CurrentConversion.IsIdentity ||
			!(info.ElementConversion.IsIdentity || info.ElementConversion is { IsImplicit: true, IsReference: true }))
			return HandleTransformationFailure<Statement>(operation,
				"Source enumerator patterns require parameterless instance members on emitted classes, with by-value Current and an identity or implicit reference element conversion.");

		var asynchronous = operation.IsAsynchronous;
		var disposeMethod = info.DisposeMethod;
		var usesAsyncDisposeSlot = disposeMethod is not null &&
			SymbolEqualityComparer.Default.Equals(disposeMethod.ContainingType,
				model.Compilation.GetTypeByMetadataName("System.IAsyncDisposable"));
		if (asynchronous &&
			(!IsPromiseCursorResult(moveNext.ReturnType, model.Compilation, returnsBoolean: true) ||
			 disposeMethod is not null &&
				(disposeMethod.Parameters.Length != 0 ||
				 !IsPromiseCursorResult(disposeMethod.ReturnType, model.Compilation, returnsBoolean: false) ||
				 !usesAsyncDisposeSlot && !IsSourceCursorMember(disposeMethod))))
			return HandleTransformationFailure<Statement>(operation,
				"Async source enumerator patterns require Task<bool> or ValueTask<bool> for MoveNextAsync, and a parameterless bound Task or ValueTask DisposeAsync when cleanup is selected.");

		var collection = Translate<Expression>(UnwrapImplicitConversions(operation.Collection), argument);
		var cursor = new Identifier(AllocateUniqueName(operation, argument, LoweringSite.UsingResourceTemp("enumerator")));
		Expression Call(IMethodSymbol method, Expression receiver)
			=> BuildMethodCallExpression(operation, method, operation.Syntax, model, receiver, [], argument, method.ContainingType);

		// Acquisition is outside try. Each successful MoveNext creates a fresh iteration binding
		// and reads Current exactly once, before deconstruction, even when the body exits abruptly.
		var acquire = new VariableDeclaration(VariableDeclarationKind.Const,
			NodeList.From(new VariableDeclarator(cursor, Call(getEnumerator, collection))));
		var read = WithOrigin(BuildAliasedPropertyAccess(cursor, GetCurrentModuleDeclaredOrConfigName(current), optional: false),
			operation.LoopControlVariable);
		var bind = WithOrigin(new VariableDeclaration(binding.Kind,
			NodeList.From(new VariableDeclarator(binding.Declarations[0].Id, read))), operation.LoopControlVariable);
		var advance = Call(moveNext, cursor);
		var loop = LabelDispatchTarget(operation, new WhileStatement(asynchronous ? new AwaitExpression(advance) : advance,
			new NestedBlockStatement(NodeList.From<Statement>(bind, body))));

		// Unlike synchronous foreach, async foreach does not probe a runtime subtype
		// for disposal when Roslyn binds no DisposeAsync method.
		if (asynchronous ? disposeMethod is null : cursorType.IsSealed &&
			!cursorType.AllInterfaces.Any(static type => type.SpecialType == SpecialType.System_IDisposable))
			return new NestedBlockStatement(NodeList.From<Statement>(acquire, loop));

		Statement cleanup;
		if (asynchronous)
		{
			var disposeCall = usesAsyncDisposeSlot
				? new CallExpression(new MemberExpression(cursor, new Identifier(Util.AsyncDisposeSlot), false, false),
					NodeList.Empty<Expression>(), optional: false)
				: Call(disposeMethod!, cursor);
			// Null cursors skip disposal without introducing an extra await suspension.
			cleanup = new IfStatement(new NonLogicalBinaryExpression(Operator.Inequality, cursor, Null),
				new NonSpecialExpressionStatement(new AwaitExpression(disposeCall)), null);
		}
		else
		{
			// For a nonsealed class the runtime subtype can implement IDisposable even when the
			// static enumerator type does not. Source classes expose the same slot used by using.
			var dispose = new MemberExpression(cursor, new Identifier(Util.DisposeSlot), computed: false, optional: true);
			cleanup = new NonSpecialExpressionStatement(new ChainExpression(
				new CallExpression(dispose, NodeList.Empty<Expression>(), optional: true)));
		}
		return new NestedBlockStatement(NodeList.From<Statement>(acquire, new TryStatement(
			new NestedBlockStatement(NodeList.From(loop)), handler: null,
			finalizer: new NestedBlockStatement(NodeList.From<Statement>(cleanup)))));
	}

	private static bool IsPromiseCursorResult(ITypeSymbol result, Compilation compilation, bool returnsBoolean)
		=> result is INamedTypeSymbol named &&
			(!returnsBoolean || (named.TypeArguments.Length == 1 && named.TypeArguments[0].SpecialType == SpecialType.System_Boolean)) &&
			(SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, compilation.GetTypeByMetadataName(
				returnsBoolean ? "System.Threading.Tasks.Task`1" : "System.Threading.Tasks.Task")) ||
			 SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, compilation.GetTypeByMetadataName(
				returnsBoolean ? "System.Threading.Tasks.ValueTask`1" : "System.Threading.Tasks.ValueTask")));

	private bool IsSourceCursorMember(ISymbol member)
		=> member.ContainingType is { TypeKind: TypeKind.Class, IsRecord: false } owner &&
			TryGetCurrentModuleDeclaredName(owner, out _) &&
			!Util.HasECMAScriptSupportMarker(owner) &&
			member is not IMethodSymbol { IsExtern: true } &&
			member is not IPropertySymbol { GetMethod.IsExtern: true };

	/// <summary>
	/// Lowers only the collection side of a foreach loop. Product hosts that own the surrounding
	/// artifact can reuse the compiler's string/iterable semantics without translating the body.
	/// </summary>
	public Expression BuildForEachLoopCollection(IForEachLoopOperation operation, SenseArgument argument)
	{
		if (IsSourceForEachCollection(operation))
			return HandleTransformationFailure<Expression>(operation,
				"Source enumerator patterns require GetEnumerator/MoveNext/Current (or their async counterparts) and disposal lowering. A source collection is not automatically a JavaScript iterable.");
		var collection = Translate<Expression>(operation.Collection, argument);
		if (operation.Collection.Type is not INamedTypeSymbol
			{ SpecialType: SpecialType.System_String } stringType)
		{
			return collection;
		}

		// JavaScript `for...of` iterates Unicode code points, while C# foreach over string yields
		// UTF-16 char units. Reuse the CLR ToCharArray mapping instead of encoding split semantics here.
		var toCharArray = stringType.GetMembers(nameof(string.ToCharArray))
			.OfType<IMethodSymbol>()
			.Single(static method => !method.IsStatic && method.Parameters.Length == 0);
		return BuildMethodCallExpression(
			operation.Collection,
			toCharArray,
			operation.Collection.Syntax,
			semanticModel: null,
			collection,
			[],
			argument,
			hostType: stringType);
	}

	/// <summary>
	/// Builds the ESTree binding for a Roslyn foreach loop without lowering its collection or body.
	/// Product hosts can reuse this when they own the surrounding loop artifact but must retain
	/// the compiler's structural tuple, KeyValuePair, and record deconstruction contract.
	/// </summary>
	public Node BuildForEachLoopBinding(IForEachLoopOperation operation, SenseArgument argument)
	{
		var binding = BuildForEachLoopBinding(operation, argument, out var bindings);
		return bindings is null ? binding : HandleTransformationFailure<Node>(operation.LoopControlVariable,
			"Custom Deconstruct requires per-iteration statements. Lower the complete foreach loop.");
	}

	private Node BuildForEachLoopBinding(IForEachLoopOperation operation, SenseArgument argument,
		out List<Statement>? bindings)
	{
		bindings = null;
		var targetTuple = GetDeconstructionTargetTuple(operation.LoopControlVariable);
		if (targetTuple is null)
			return CreateForEachLoopBinding(Translate<Node>(operation.LoopControlVariable, argument));

		var syntax = (ForEachVariableStatementSyntax)operation.Syntax;
		var model = operation.SemanticModel!;
		var info = model.GetDeconstructionInfo(syntax);
		var elementType = model.GetForEachStatementInfo(syntax).ElementType!;
		if (HasForEachDeconstructCall(info))
			bindings = [];
		var pattern = BuildForEachDeconstructionPattern(targetTuple, elementType, info, argument, bindings);
		return CreateForEachLoopBinding(pattern);
	}

	private static bool HasForEachDeconstructCall(DeconstructionInfo info)
	{
		if (info.Method is { } method && (SourceExtensionMember.IsInstanceExtension(method) ||
			(!method.ContainingType.IsRecord && !IsKeyValuePairType(method.ContainingType))))
			return true;
		return !info.Nested.IsDefaultOrEmpty && info.Nested.Any(HasForEachDeconstructCall);
	}

	private Node BuildForEachDeconstructionPattern(
		ITupleOperation targetTuple,
		ITypeSymbol sourceType,
		DeconstructionInfo info,
		SenseArgument argument,
		List<Statement>? bindings)
	{
		var namedType = sourceType as INamedTypeSymbol;
		var method = info.Method;
		var extension = method is not null && SourceExtensionMember.IsInstanceExtension(method);
		var isPair = !extension && namedType is not null && IsKeyValuePairType(namedType);
		var useProperties = !extension && (sourceType.IsTupleType || ShouldLowerStructurally(namedType));
		if (namedType is { IsRecord: true } && !extension && method is { IsImplicitlyDeclared: false } &&
			!method.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() ==
				"System.Runtime.CompilerServices.CompilerGeneratedAttribute"))
			return HandleTransformationFailure<Node>(targetTuple,
				$"Authored Deconstruct method on structural record '{sourceType}' requires a runtime method body. Use a positional record or an ordinary class.");

		if (namedType is { IsRecord: true } && method is not null && !extension)
			ValidateStructuralPositionalMembers(targetTuple, namedType, method);

		var requiresCall = !isPair && !useProperties;
		if (requiresCall && !extension && sourceType.IsValueType && !IsLoweredReadonlyStruct(sourceType))
			return HandleTransformationFailure<Node>(targetTuple,
				$"Custom Deconstruct on struct type '{sourceType.ToDisplayString(Jazor.Common.Format.NameFormat)}' is not supported because member struct runtime declarations are not emitted.");

		var children = bindings is null ? null : new List<Statement>();
		var properties = new List<Node>();
		var elements = new List<Node?>();
		for (var index = 0; index < targetTuple.Elements.Length; index++)
		{
			var targetElement = targetTuple.Elements[index];
			if (targetElement is IDiscardOperation or IDeclarationExpressionOperation { Expression: IDiscardOperation })
			{
				if (!useProperties)
					elements.Add(null);
				continue;
			}

			string propertyName = "";
			ITypeSymbol slotType;
			if (useProperties)
				GetForEachSourceSlot(namedType!, index, out propertyName, out slotType);
			else
				slotType = isPair ? namedType!.TypeArguments[index] : GetDeconstructOutputType(method!, index);

			var slot = info.Nested[index];
			Node value;
			if (GetDeconstructionTargetTuple(targetElement) is { } nested)
				value = BuildForEachDeconstructionPattern(nested, slotType, slot, argument, children);
			else
			{
				if (bindings is not null && slot.Conversion is { IsIdentity: false, IsReference: false, IsBoxing: false })
					return HandleTransformationFailure<Node>(targetElement,
						$"Conversion from '{slotType}' to '{targetElement.Type}' in foreach deconstruction is not supported. Use var and convert the value in the loop body.");
				value = Translate<Expression>(targetElement, argument);
			}

			if (useProperties)
				properties.Add(new AssignmentProperty(CreateObjectPropertyKey(propertyName), value, computed: false, shorthand: false));
			else
				elements.Add(value);
		}

		var pattern = WithOrigin<Node>(useProperties ? new ObjectPattern(NodeList.From(properties))
			: new ArrayPattern(NodeList.From(elements)), targetTuple);
		if (bindings is null)
			return pattern;

		// Bind only the immediate outputs at each level. A nested structural read
		// (e.g. destructuring null) must not precede an earlier sibling's Deconstruct.
		var input = WithOrigin(new Identifier(
			AllocateUniqueName(targetTuple, argument, LoweringSite.TupleDeconstructionSource())), targetTuple);
		Expression initializer = input;
		if (requiresCall)
		{
			// Out slots have no incoming value, even when an authored local shadows 'undefined'.
			var args = targetTuple.Elements.Select(static _ =>
				(Expression)new NonUpdateUnaryExpression(Acornima.Operator.Void, new NumericLiteral(0, "0"))).ToList();
			var call = extension
				? BuildExtensionDeconstructCall(targetTuple, method!, input, args, argument)
				: TryBuildEcmascriptInlineExpression(method!, input, args, argument, out var inline)
					? inline!
					: BuildMethodCallExpression(targetTuple, method!, targetTuple.Syntax, targetTuple.SemanticModel, input, args, argument, sourceType);
			initializer = WithOrigin(call, targetTuple);
		}
		bindings.Add(WithOrigin(new VariableDeclaration(VariableDeclarationKind.Let,
			NodeList.From(new VariableDeclarator(pattern, initializer))), targetTuple));
		bindings.AddRange(children!);
		return input;
	}

	private static bool IsKeyValuePairType(INamedTypeSymbol sourceType)
		=> sourceType.OriginalDefinition.MetadataName == "KeyValuePair`2" &&
		   sourceType.OriginalDefinition.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";

	private void GetForEachSourceSlot(
		INamedTypeSymbol sourceType,
		int index,
		out string propertyName,
		out ITypeSymbol propertyType)
	{
		if (sourceType.IsTupleType)
		{
			var field = sourceType.TupleElements[index];
			propertyName = GetTupleRuntimeFieldName(field);
			propertyType = field.Type;
			return;
		}

		// Roslyn has already bound the structural record's deconstruction arity.
		_ = TryGetStructuralRuntimeProperty(sourceType, index, out propertyName, out propertyType);
	}

	private static Node CreateForEachLoopBinding(Node loopControl)
	{
		var declarator = loopControl as VariableDeclarator
			?? new VariableDeclarator(loopControl, null);

		return new VariableDeclaration(
			VariableDeclarationKind.Let,
			NodeList.From([declarator]));
	}

	/// <summary>
	/// 处理 for 循环操作
	/// C# 示例：
	/// for (int i = 0; i < 10; i++) {
	///     Console.WriteLine(i);
	/// }
	/// 转换结果：for (let i = 0; i < 10; i++) { console.log(i); }
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitForLoop(IForLoopOperation operation, SenseArgument argument)
	{
		StatementOrExpression? init = CreateForLoopInitializer(operation.Before, argument);
		Expression? test = null;

		if (operation.Condition is not null)
		{
			test = Translate<Expression>(operation.Condition, argument);
		}

		// 处理多个 AtLoopBottom 操作的情况
		// IForLoopOperation.AtLoopBottom 出现“多个”运算并不代表 C# 支持写多个迭代表达式，
		// 而是 Roslyn 在 lowering 阶段把源码里的一个迭代表达式拆成多条中间指令。
		// 常见场景：
		// 1. 复合赋值  i += x + y  →  先算临时变量，再执行加法赋值
		// 2. 方法调用  M(out var tmp)  →  调用 + 丢弃返回值
		// 3. 异步/迭代器状态机生成
		// 遍历列表时按顺序依次输出即可，源代码层面仍只有一段“迭代表达式”。        
		Expression? updateExpression = null;
		if (operation.AtLoopBottom.Length > 0)
		{
			// 如果只有一个操作，直接使用
			if (operation.AtLoopBottom.Length == 1)
			{
				updateExpression = TranslateForLoopUpdateExpression(operation.AtLoopBottom[0], argument);
			}
			else
			{
				// 如果有多个操作，将它们组合成一个逗号表达式
				var expressions = new List<Expression>();
				foreach (var atLoopBottomOp in operation.AtLoopBottom)
				{
					var expr = TranslateForLoopUpdateExpression(atLoopBottomOp, argument);
					expressions.Add(expr);
				}

				// This branch starts with more than one AtLoopBottom operation and every bound
				// operation yields one expression, so the sequence always has at least two items.
				updateExpression = expressions[0];
				for (int i = 1; i < expressions.Count; i++)
				{
					updateExpression = new SequenceExpression(
						NodeList.From([updateExpression, expressions[i]])
					);
				}
			}
		}

		var body = Translate<Statement>(operation.Body, argument);
		if (init is VariableDeclaration declaration && HasCapturedForControlVariable(operation))
		{
			// C# for declares one control-variable binding for the whole loop. JavaScript `let` in a
			// for initializer instead creates a fresh binding for each iteration, so callbacks would
			// observe different values. Keep the declaration in an equivalent lexical block and leave
			// the JS for initializer empty whenever Roslyn proves a nested function captures it.
			return new NestedBlockStatement(NodeList.From<Statement>(
				declaration,
				LabelDispatchTarget(operation, new ForStatement(null, test, updateExpression, body))));
		}

		return LabelDispatchTarget(operation, new ForStatement(init, test, updateExpression, body));
	}

	private static bool HasCapturedForControlVariable(IForLoopOperation operation)
	{
		foreach (var localReference in operation.Descendants().OfType<ILocalReferenceOperation>())
		{
			if (!operation.Locals.Any(local => SymbolEqualityComparer.Default.Equals(local, localReference.Local)))
				continue;

			for (IOperation? ancestor = localReference.Parent;
				 ancestor is not null && !ReferenceEquals(ancestor, operation);
				 ancestor = ancestor.Parent)
			{
				if (ancestor is IAnonymousFunctionOperation or ILocalFunctionOperation)
					return true;
			}
		}

		return false;
	}

	private Expression TranslateForLoopUpdateExpression(IOperation operation, SenseArgument argument)
		// IForLoopOperation.AtLoopBottom contains expression statements in valid C# input.
		=> Translate<NonSpecialExpressionStatement>(operation, argument).Expression;

	private StatementOrExpression? CreateForLoopInitializer(IEnumerable<IOperation> beforeOperations, SenseArgument argument)
	{
		var declarations = new List<VariableDeclarator>();
		var expressions = new List<Expression>();

		foreach (var before in beforeOperations)
		{
			var node = Visit(before, argument);
			switch (node)
			{
				case VariableDeclaration declaration:
					if (declaration.Declarations.Count > 0)
						declarations.AddRange(declaration.Declarations);
					break;

				case NonSpecialExpressionStatement statement:
					expressions.Add(statement.Expression);
					break;

				default:
					return HandleTransformationFailure<StatementOrExpression>(
						before,
						"For loop initializer could not be translated to JavaScript.");
			}
		}

		if (declarations.Count > 0)
			return new VariableDeclaration(VariableDeclarationKind.Let, NodeList.From(declarations));

		if (expressions.Count == 0)
			return null;

		if (expressions.Count == 1)
			return expressions[0];

		return new SequenceExpression(NodeList.From(expressions));
	}

	/// <summary>
	/// 处理 while 和 do-while 循环操作
	/// C# 示例：
	/// while (condition) { ... }        → while (condition) { ... }
	/// do { ... } while (condition);    → do { ... } while (condition);
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitWhileLoop(IWhileLoopOperation operation, SenseArgument argument)
	{
		var test = Translate<Expression>(operation.Condition!, argument);
		var body = Translate<Statement>(operation.Body, argument);

		// ConditionIsTop: true = while (条件在顶部), false = do-while (条件在底部)
		if (!operation.ConditionIsTop)
			return LabelDispatchTarget(operation, new DoWhileStatement(body, test));
		else
			return LabelDispatchTarget(operation, new WhileStatement(test, body));
	}

}
