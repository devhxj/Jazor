// File: SemanticWalker.cs.Pattern.cs
// Purpose: Lowers C# pattern matching, type checks, and pattern-based switch control flow.
// 重点是单次求值、变量绑定时机与可证明的 interface folding；不可证明的 erased runtime check 必须失败。
/*
IPatternOperation  (base: InputType, NarrowedType)
 ├─ 常见的上下文（pattern 可直接出现在这些位置）
 │   ├─ IIsPatternOperation
 │   │   ├─ Value : IOperation
 │   │   └─ Pattern : IPatternOperation
 │   ├─ IPatternCaseClauseOperation  (switch/case 语句的 case)
 │   │   ├─ Pattern : IPatternOperation
 │   │   ├─ Guard : IOperation? 
 │   │   └─ Label : ILabelSymbol?
 │   ├─ ISwitchExpressionArmOperation (switch expression 的 arm)
 │   │   ├─ Pattern : IPatternOperation
 │   │   ├─ Guard : IOperation?
 │   │   └─ Value : IOperation (右侧表达式)
 │   ├─ IRangeCaseClauseOperation (range case; 相关于 pattern 的分支 VB特有)
 │   │   ├─ MinimumValue : IOperation?
 │   │   ├─ MaximumValue : IOperation?
 │   │   └─ (可能与 pattern 组合的其它成员)
 │   └─ 其它位置（如分析/推断 API 中直接使用 IPatternOperation）
 ├─ 具体的 pattern 类型（均为 IPatternOperation 的实现）
 │   ├─ IConstantPatternOperation
 │   │   └─ Value : IOperation (ILiteralOperation / IConversionOperation / IFieldReferenceOperation / ...)
 │   ├─ IDeclarationPatternOperation
 │   │   ├─ DeclaredSymbol : ISymbol  (绑定到的新变量)
 │   │   ├─ MatchesNull : bool
 │   │   └─ MatchedType : ITypeSymbol
 │   ├─ IDiscardPatternOperation
 │   │   └─ (表示 `_`)  (仅 InputType / NarrowedType)
 │   ├─ ITypePatternOperation
 │   │   ├─ MatchedType : ITypeSymbol
 │   │   └─ (InputType / NarrowedType)
 │   ├─ IRelationalPatternOperation
 │   │   ├─ OperatorKind : BinaryOperatorKind (LessThan / GreaterThan / Equals / NotEquals / ...)
 │   │   └─ Value : IOperation (Literal / FieldRef / Conversion / ...)
 │   ├─ INegatedPatternOperation
 │   │   └─ Pattern : IPatternOperation
 │   ├─ IBinaryPatternOperation
 │   │   ├─ OperatorKind : BinaryOperatorKind (And / Or)
 │   │   ├─ LeftPattern : IPatternOperation
 │   │   └─ RightPattern : IPatternOperation
 │   ├─ IRecursivePatternOperation
 │   │   ├─ MatchedType : ITypeSymbol
 │   │   ├─ DeconstructSymbol : ISymbol? (Deconstruct 方法符号，若有)
 │   │   ├─ DeclaredSymbol : ISymbol? (模式绑定的符号，如命名元组/变量)
 │   │   ├─ DeconstructionSubpatterns[] : ImmutableArray<IPatternOperation>  (位置式 / positional 子模式)
 │   │   └─ PropertySubpatterns[] : ImmutableArray<IPropertySubpatternOperation>
 │   │       └─ IPropertySubpatternOperation
 │   │           ├─ Member : ISymbol (属性/字段/成员符号)
 │   │           └─ Pattern : IPatternOperation (可递归)
 │   ├─ IListPatternOperation (list / list pattern)
 │   │   ├─ patterns[] : ImmutableArray<IPatternOperation> (按索引的子模式)
 │   │   ├─ LengthSymbol : ISymbol? (Length/Count property，可能为 null)
 │   │   ├─ IndexerSymbol : ISymbol? (indexer 或隐式索引器)
 │   │   └─ DeclaredSymbol : ISymbol? (若列表模式绑定一个变量)
 │   ├─ ISlicePatternOperation
 │   │   ├─ SliceSymbol : ISymbol? (索引/切片相关符号，可能为 null)
 │   │   ├─ Pattern : IPatternOperation? (切片内子模式，或 null 表示省略)
 │   │   └─ (InputType / NarrowedType)
 │   └─ 可能的扩展/语言特性 pattern（比如组合/新的子类型）
 └─ 递归与嵌套说明
     ├─ 任一 IPatternOperation 都可以出现在另一个 pattern 的子位置（例如 Binary/Negated/Recursive 的子 Pattern）
     ├─ Pattern 可作为 switch/case/arm 的顶层（无需通过 IIsPatternOperation 包裹）
     └─ IIsPatternOperation 只是表达式层面 (expr is pattern) 的容器，而非 pattern 的唯一父节点

IIsPatternOperation
 ├─ Value : IOperation (任意表达式)
 └─ Pattern : IPatternOperation
     ├─ IConstantPatternOperation
     │   └─ Value : IOperation (常见：ILiteralOperation / IConversionOperation / IFieldReferenceOperation / ...)
     ├─ IDeclarationPatternOperation
     │   ├─ DeclaredSymbol : ISymbol (绑定到的新变量)
     │   ├─ MatchesNull : bool
     │   └─ MatchedType : ITypeSymbol
     ├─ IDiscardPatternOperation
     │   └─ (表示 `_`) (继承 IPatternOperation 的 InputType / NarrowedType)
     ├─ ITypePatternOperation
     │   ├─ MatchedType : ITypeSymbol
     │   └─ (InputType, NarrowedType 来自 IPatternOperation)
     ├─ IRelationalPatternOperation
     │   ├─ OperatorKind : BinaryOperatorKind (LessThan / GreaterThan / Equals / NotEquals / ...)
     │   └─ Value : IOperation (Literal / FieldRef / Conversion / ...)
     ├─ INegatedPatternOperation
     │   └─ Pattern : IPatternOperation
     ├─ IBinaryPatternOperation
     │   ├─ OperatorKind : BinaryOperatorKind (And / Or)
     │   ├─ LeftPattern : IPatternOperation
     │   └─ RightPattern : IPatternOperation
     ├─ IRecursivePatternOperation
     │   ├─ MatchedType : ITypeSymbol
     │   ├─ DeconstructSymbol : ISymbol? (Deconstruct 方法符号，若有)
     │   ├─ DeclaredSymbol : ISymbol? (绑定到的变量/命名元组等)
     │   ├─ DeconstructionSubpatterns[] : ImmutableArray<IPatternOperation>  (位置式/析构子模式 / positional subpatterns)
     │   └─ PropertySubpatterns[] : ImmutableArray<IPropertySubpatternOperation>
     │       └─ IPropertySubpatternOperation
     │           ├─ Member : ISymbol (属性/字段/成员符号)
     │           └─ Pattern : IPatternOperation (可递归：Constant/Declaration/Recursive/...)
     ├─ IListPatternOperation (list / list pattern)
     │   ├─ patterns[] : ImmutableArray<IPatternOperation> (按索引的子模式)
     │   ├─ LengthSymbol : ISymbol? (Length/Count property, 可为 null 表示不可用)
     │   ├─ IndexerSymbol : ISymbol? (indexer 或隐式索引器)
     │   └─ DeclaredSymbol : ISymbol? (若列表模式绑定一个变量)
     ├─ ISlicePatternOperation
     │   ├─ SliceSymbol : ISymbol? (索引/切片相关符号，可能为 null)
     │   ├─ Pattern : IPatternOperation? (切片内的子模式，或 null 表示省略)
     │   └─ (InputType / NarrowedType)
     └─ 其他相关/组合节点
         ├─ IPropertySubpatternOperation (见上)
         ├─ IPatternCaseClauseOperation / ISwitchExpressionArmOperation
         │   ├─ Pattern : IPatternOperation
         │   ├─ Guard : IOperation? (可选守卫)
         │   └─ Label : ILabelSymbol?
         └─ IPatternOperation（基接口）
             ├─ InputType : ITypeSymbol (模式的输入类型)
             └─ NarrowedType : ITypeSymbol (匹配成功后被“缩窄”的类型)
*/
using Acornima;
using Acornima.Ast;
using Jazor.Common;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;

namespace Jazor.Compiler;

/// <summary>
/// 负责把 Roslyn pattern operation 转换为 JavaScript 条件表达式和分支条件。
/// </summary>
/// <remarks>
/// 模式匹配优先使用编译期可证明的信息折叠结果；无法证明时才生成显式 AST 检查。
/// 复杂模式可能需要缓存输入值，以保证源表达式只求值一次并保持原有副作用顺序。
/// </remarks>
public partial class SemanticWalker
{
	/// <summary>
	/// 处理类型检查操作（is 运算符）
	/// C# 示例：
	/// obj is string   // 检查对象是否为特定类型
	/// typeof obj === 'string'
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitIsType(IIsTypeOperation operation, SenseArgument argument)
	{
		var value = Translate<Expression>(operation.ValueOperand, argument);
		// C# represents `is not T` as INegatedPatternOperation. IIsTypeOperation therefore
		// carries only the positive type test in the compiler's official C# input domain.
		return CreateTypeMatchExpr(operation, operation.TypeOperand, value, context: argument);
	}

	/// <summary>
	/// 处理 is 模式匹配操作
	/// C# 示例：
	/// obj is int value                    // 模式匹配并声明变量
	/// x is > 0 and < 10                   // 关系模式匹配
	/// input is "hello"                    // 常量模式匹配
	/// 转换结果：对于复杂模式，替换占位符并返回条件表达式
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitIsPattern(IIsPatternOperation operation, SenseArgument argument)
	{
		// 获取被测试的值作为 PatternInput
		var inputValue = Translate<Expression>(operation.Value, argument);
		var patternArg = argument.WithPatternInput(inputValue);
		var expr = Translate<Expression>(operation.Pattern, patternArg);
		return Optimizer.OptimizeLogical(expr);
	}

	/// <summary>
	/// 处理模式 case 子句操作
	/// C# 示例：
	/// switch (obj) {
	///     case string s when s.Length > 0:
	///         Console.WriteLine(s);
	///         break;
	/// }
	/// 转换结果：转换为条件表达式（用于模式匹配的 switch 语句）
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitPatternCaseClause(IPatternCaseClauseOperation operation, SenseArgument argument)
	{
		// IPatternCaseClauseOperation 没有 Value 属性
		// 只返回条件表达式（模式检查 + when 守卫）
		// 实际的语句体由 VisitSwitch 的 Body 部分处理
		var condition = Translate<Expression>(operation.Pattern, argument);

		// 处理when子句
		if (operation.Guard is not null)
		{
			var guard = Translate<Expression>(operation.Guard, argument);
			condition = new LogicalExpression(Operator.LogicalAnd, condition, guard);
		}

		return condition;
	}

	/// <summary>
	/// 处理 switch 表达式操作
	/// C# 示例：
	/// var result = value switch {
	///     1 => "One",              // 常量模式
	///     string s => $"String: {s}", // 类型模式
	///     { Length: > 5 } => "Long",   // 属性模式
	///     var x when x > 0 => "Positive", // when 子句
	///     _ => "Other"             // 默认模式
	/// };
	/// 转换结果：根据模式复杂度转换为嵌套条件表达式或函数调用
	/// <summary>
	/// 将C# switch表达式转换为JavaScript switch语句或IIFE
	/// 非模式匹配switch转换为switch语句，模式匹配switch转换为IIFE
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitSwitchExpression(ISwitchExpressionOperation operation, SenseArgument argument)
	{
		var input = Translate<Expression>(operation.Value, argument);

		// 复杂模式匹配switch，生成健全的IIFE保证副作用顺序
		// 采用分层判断：先模式匹配，后when条件，确保求值节拍与C#一致
		var iifeArg = EnsureScopeContext(operation, argument).EnterEmissionScope(operation, ScopeSite.SwitchExpressionIife());
		var statements = new List<Statement>();

		// input 可能是方法调用或一个复杂表达式，此处定义一个中间变量存储其值
		var id = new Identifier(AllocateUniqueName(operation.Value, iifeArg, LoweringSite.SwitchExpressionInput()));
		var inputVar = new VariableDeclaration(
			VariableDeclarationKind.Const,
			NodeList.From(new VariableDeclarator(id, input))
		);

		// 设置 PatternInput 为输入变量，传递给所有 arm
		var armArg = iifeArg.WithPatternInput(id);

		// 处理所有模式，采用嵌套if确保副作用顺序
		foreach (var arm in operation.Arms)
			Translate(statements, arm, armArg);

		statements.Insert(0, inputVar);
		var functionBody = new FunctionBody(NodeList.From(MaterializeScopedStatements(iifeArg, statements)), strict: true);
		var arrowFunction = new ArrowFunctionExpression(
			NodeList.From<Node>(),
			functionBody,
			expression: false,
			async: ContainsAwaitOperation(operation)
		);

		// 立即调用箭头函数
		return new CallExpression(arrowFunction, NodeList.From<Expression>(), optional: false);
	}

	/// <summary>
	/// 处理 switch 表达式分支操作
	/// 根据上下文返回SwitchCase（传统switch）或Statement（模式匹配）
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitSwitchExpressionArm(ISwitchExpressionArmOperation operation, SenseArgument argument)
	{
		var value = Translate<Expression>(operation.Value, argument);

		// Discard only becomes unconditional when it has no guard.
		if (operation.Pattern.Kind == OperationKind.DiscardPattern)
		{
			if (operation.Guard is null)
				return new ReturnStatement(value);

			var guard = Translate<Expression>(operation.Guard, argument);
			return new IfStatement(guard, new ReturnStatement(value), null);
		}

		else
		{
			var condition = Translate<Expression>(operation.Pattern, argument);

			// 处理when子句
			if (operation.Guard is not null)
			{
				var guard = Translate<Expression>(operation.Guard, argument);
				condition = new LogicalExpression(Operator.LogicalAnd, condition, guard);
			}

			return new IfStatement(condition, new ReturnStatement(value), null);
		}
	}

	/// <summary>
	/// 处理递归模式操作
	/// </summary>
	/// <remarks>
	/// C# 示例：
	/// <code>
	/// // 属性模式（显式 class，保留 nominal runtime type check）
	/// obj is Person { Name: "John", Age: > 18 }
	/// // → obj instanceof Person && obj.Name === "John" && obj.Age > 18
	///
	/// // 位置式元组模式
	/// value is (int x, string y)
	/// // → typeof value === "object" && value.Item1 !== undefined && value.Item2 !== undefined
	///
	/// // 位置式 record 模式（structural lowering）
	/// obj is Person("John", 18)
	/// // → obj.name === "John" && obj.age === 18
	///
	/// // 混合模式（显式 class）
	/// data is Point(int x, int y) { Z: > 0 }
	/// // → data instanceof Point && positional match && data.Z > 0
	/// </code>
	/// </remarks>
	/// <param name="operation">递归模式操作</param>
	/// <param name="argument">用于存放临时变量定义的上下文</param>
	/// <returns>JavaScript组合条件表达式（使用&amp;&amp;连接所有条件）</returns>
	public override Node? VisitRecursivePattern(IRecursivePatternOperation operation, SenseArgument argument)
	{
		// Roslyn binds the runtime positional protocol to the ITuple type itself,
		// including for an empty () pattern and a type parameter constrained to ITuple.
		if (operation.DeconstructSymbol is INamedTypeSymbol)
			return HandleTransformationFailure<Node>(operation,
				$"Positional pattern on '{operation.InputType.ToDisplayString(Format.NameFormat)}' relies on the runtime 'System.Runtime.CompilerServices.ITuple' protocol, which erased tuples do not provide. Match against a tuple-typed value or a type exposing a Deconstruct method instead.");

		var positionalType = operation.MatchedType as INamedTypeSymbol;
		if (operation.MatchedType.IsTupleType)
		{
			// Tuple element names belong to the input's emitted slots, while Roslyn's
			// identity conversion also recognizes the unnamed ValueTuple spelling.
			positionalType = UnwrapNullableValueType(operation.InputType) as INamedTypeSymbol;
			if (positionalType?.IsTupleType != true ||
				!((CSharpCompilation)operation.SemanticModel!.Compilation).ClassifyConversion(positionalType, operation.MatchedType).IsIdentity)
				return HandleTransformationFailure<Node>(operation,
					"A runtime tuple type check cannot recover the CLR identity of an erased tuple. Match against a statically tuple-typed value instead.");
		}

		var conditions = new List<Expression>();
		var targetExpr = GetPatternRefrence(operation, argument);
		var patternArgument = argument;
		targetExpr = StabilizePatternExpression(operation, targetExpr, argument, "recursive", out var targetInitialization);
		if (targetInitialization is not null)
			patternArgument = argument.WithPatternInput(targetExpr);

		// A recursive record pattern can inspect a value already known to be a
		// record. A type prefix on a broader input still needs nominal identity.
		var knownStructuralType = IsStructuralType(operation.MatchedType) &&
			IsStaticallyCompatibleStructuralPattern(operation);
		if (!operation.MatchedType.IsAnonymousType &&
			!operation.MatchedType.IsTupleType &&
			!knownStructuralType &&
			operation.MatchedType.SpecialType != SpecialType.System_Object &&
			!IsRecursivePatternTypeMatchStaticallyTrue(operation))
		{
			var typeCheck = CreateTypeMatchExpr(operation, operation.MatchedType, targetExpr, context: patternArgument);
			conditions.Add(typeCheck);
		}

		// Test for null before accessing tuple/record slots or invoking Deconstruct.
		if (operation.PropertySubpatterns.Length > 0 ||
			operation.DeconstructionSubpatterns.Length > 0 &&
			(knownStructuralType && operation.InputType.IsReferenceType || IsNullableType(operation.InputType)))
		{
			conditions.Add(new NonLogicalBinaryExpression(Operator.Inequality, targetExpr, Null));
		}

		// C# deconstructs and matches the positional arguments before reading
		// properties in a combined pattern. A failed position short-circuits the getters.
		if (operation.DeconstructionSubpatterns.Length > 0)
		{
			ProcessPositionalSubpatterns(operation, positionalType, targetExpr, conditions, patternArgument);
		}

		if (operation.PropertySubpatterns.Length > 0)
		{
			var canCheckPropertyExistence = CanUseInOperatorForPropertyExistenceCheck(
				operation.MatchedType ?? operation.InputType);

			foreach (var propertySubpattern in operation.PropertySubpatterns)
			{
				// A successfully-bound property subpattern always carries its selected member.
				// Missing members are C# binding errors and never reach lowering.
				var m = (IMemberReferenceOperation)propertySubpattern.Member!;
				var propertyAccess = BuildPatternMemberAccess(m, targetExpr, patternArgument, out var existencePropertyName);
				var propertyArg = patternArgument.WithPatternInput(propertyAccess);
				var right = Translate<Expression>(propertySubpattern.Pattern, propertyArg);
				if (canCheckPropertyExistence && !string.IsNullOrEmpty(existencePropertyName))
				{
					var exists = new NonLogicalBinaryExpression(
						Operator.In,
						CreateStringLiteral(existencePropertyName!),
						targetExpr);
					conditions.Add(exists);
				}

				conditions.Add(right);
			}
		}

		if (conditions.Count == 0)
			conditions.Add(BuildRecursivePatternFallbackMatch(operation, targetExpr));

		if (operation.DeclaredSymbol is not null)
			conditions.Add(BuildPatternDeclaredSymbolAssignment(operation.DeclaredSymbol, targetExpr, operation, argument));

		var result = conditions[0];
		for (int i = 1; i < conditions.Count; i++)
			result = new LogicalExpression(Operator.LogicalAnd, result, conditions[i]);
		return PrependEvaluation(targetInitialization, result);
	}

	/// <summary>
	/// 处理常量模式操作
	/// C# 示例：
	/// obj is 42              // 常量模式匹配
	/// obj is "hello"         // 字符串常量模式
	/// obj is null            // null 常量模式
	/// 转换结果：返回常量字面量进行比较
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitConstantPattern(IConstantPatternOperation operation, SenseArgument argument)
	{
		var expr = Translate<Expression>(operation.Value, argument);

		// 如果有 PatternInput，生成比较表达式
		if (argument.PatternInput is not null)
		{
			var @operator = expr is Literal literal && literal.Kind == TokenKind.NullLiteral
				? Operator.Equality
				: Operator.StrictEquality;
			return new NonLogicalBinaryExpression(@operator, argument.PatternInput, expr);
		}

		// 如果没有 PatternInput，直接返回值表达式（可能在某些特殊场景下）
		return expr;
	}

	/// <summary>
	/// 处理声明模式操作
	/// C# 示例：
	/// obj is int value        // 类型模式声明
	/// obj is string { Length: > 0 } str // 属性模式声明
	/// 转换结果：转换为变量声明 let value / let str
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitDeclarationPattern(IDeclarationPatternOperation operation, SenseArgument argument)
		=> BuildDeclarationPattern(operation, null, argument);

	/// <summary>
	/// 处理丢弃模式操作
	/// C# 示例：
	/// value switch {
	///     _ => "Default",              // 丢弃模式，总是匹配
	///     var _ => "Any value",        // 丢弃模式变量声明
	/// }
	/// obj is _                         // 丢弃模式类型检查
	/// 转换结果：转换为JavaScript的true条件表达式
	/// 丢弃模式表示"总是匹配"，在条件判断中等价于true
	/// </summary>
	/// <param name="operation">丢弃模式操作</param>
	/// <param name="argument">当前operation所属的父operation</param>
	/// <returns>JavaScript布尔字面量true</returns>
	public override Node? VisitDiscardPattern(IDiscardPatternOperation operation, SenseArgument argument)
	{
		// 丢弃模式的条件判断转换
		// C# 示例：_ 表示"总是匹配"的模式
		// 转换结果：生成JavaScript的true字面量
		// 因为丢弃模式在任何情况下都应该匹配成功

		// 丢弃模式总是匹配，返回true字面量
		return new BooleanLiteral(true, "true");
	}

	/// <summary>
	/// 处理属性子模式操作
	/// C# 示例：
	/// obj is { Name: "John" }             // 属性模式中的 Name: "John" 部分
	/// person is { Age: > 18 }             // 属性条件模式
	/// item is { Length: var len }         // 属性声明模式
	/// data is { Count: not 0 }            // 属性取反模式
	/// 转换结果：转换为JavaScript的属性访问和比较表达式
	/// Name: "John" 转换为 obj.Name === "John"
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitPropertySubpattern(IPropertySubpatternOperation operation, SenseArgument argument)
	{
		var obj = GetPatternRefrence(operation, argument);
		// A bound C# property subpattern always identifies a field/property member.
		var memberReference = (IMemberReferenceOperation)operation.Member!;
		var propertyAccess = BuildPatternMemberAccess(memberReference, obj, argument, out _);
		var patternArg = argument.WithPatternInput(propertyAccess);
		return Translate<Expression>(operation.Pattern, patternArg);
	}

	private Expression BuildPatternMemberAccess(
		IMemberReferenceOperation memberReference,
		Expression targetExpr,
		SenseArgument argument,
		out string? existencePropertyName)
	{
		existencePropertyName = null;
		var symbol = GetWhiteListSymbol(memberReference);
		var mapperExpr = GetWhiteListExpression(symbol, argument, [], targetExpr, out var alias, memberReference);
		if (mapperExpr is not null)
			return mapperExpr;

		if (!string.IsNullOrEmpty(alias))
		{
			existencePropertyName = GetAliasedPropertyKey(alias!);
			return BuildAliasedPropertyAccess(targetExpr, alias!, optional: false);
		}

		RejectUnsupportedRuntimeFallback(memberReference, symbol, "pattern property access", memberReference.Instance?.Type ?? memberReference.Member.ContainingType);
		var configuredName = Util.GetConfigOrSymbolName(memberReference.Member);
		existencePropertyName = GetAliasedPropertyKey(configuredName);
		return BuildAliasedPropertyAccess(targetExpr, configuredName, optional: false);
	}

	/// <summary>
	/// 处理取反模式操作
	/// C# 示例：
	/// obj is not null         // not 模式
	/// value is not 0          // 取反常量模式
	/// item is not { IsValid: false } // 取反属性模式
	/// 转换结果：转换为JavaScript的逻辑非操作符（!）
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitNegatedPattern(INegatedPatternOperation operation, SenseArgument argument)
	{
		// 取反模式的条件判断转换
		// C# 示例：obj is not null 是一个布尔条件表达式
		//         value is not 0 检查值是否不等于0
		// 转换结果：生成JavaScript的逻辑非表达式

		// 访问内部模式并转换为表达式
		var expr = Translate<Expression>(operation.Pattern, argument);

		// 使用NonUpdateUnaryExpression处理逻辑非操作
		return new NonUpdateUnaryExpression(Operator.LogicalNot, expr);
	}

	/// <summary>
	/// 处理二元模式操作
	/// C# 示例：
	/// value is > 0 and < 100              // and 模式（组合条件）
	/// obj is string or int                // or 模式（类型选择）
	/// item is not null and [1, 2, 3]     // 复杂and模式
	/// data is { Length: > 5 } or null    // 属性模式与or组合
	/// 转换结果：转换为JavaScript的逻辑表达式（&amp;&amp; 或 ||）
	/// and 模式转换为 (left) &amp;&amp; (right)，or 模式转换为 (left) || (right)
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitBinaryPattern(IBinaryPatternOperation operation, SenseArgument argument)
	{
		// 二元模式的条件判断转换
		// C# 示例：value is > 0 and < 100 是一个布尔条件表达式
		//         obj is string or int 检查对象是否为指定类型中的任意一种
		// 转换结果：生成相应的JavaScript逻辑表达式

		// 访问左右两个子模式
		var patternArgument = argument;
		Expression? patternInitialization = null;
		if (argument.PatternInput is not null)
		{
			var stabilizedInput = StabilizePatternExpression(operation, argument.PatternInput, argument, "binary", out patternInitialization);
			if (patternInitialization is not null)
				patternArgument = argument.WithPatternInput(stabilizedInput);
		}

		var left = Translate<Expression>(operation.LeftPattern, patternArgument);
		var right = Translate<Expression>(operation.RightPattern, patternArgument);

		// 检查模式的类型来确定操作符
		// C# binary patterns are restricted by grammar to `and` and `or`.
		var @operator = operation.OperatorKind == BinaryOperatorKind.And
			? Operator.LogicalAnd
			: Operator.LogicalOr;

		// Keep pattern-specific null-guard normalization in the shared AST optimizer so
		// `is`, switch cases and switch expressions lower the same way. Any cache is
		// prepended afterwards, making its identifier safe for the optimizer to reason about.
		var result = Optimizer.OptimizeLogical(new LogicalExpression(@operator, left, right));
		return PrependEvaluation(patternInitialization, result);
	}

	/// <summary>
	/// 处理关系模式操作
	/// C# 示例：
	/// value is > 0            // 大于模式
	/// age is >= 18 and <= 65  // 组合关系模式
	/// score is < 60           // 小于模式
	/// 转换结果：转换为JavaScript的关系比较表达式
	/// value > 0, age >= 18, score < 60
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
		public override Node? VisitRelationalPattern(IRelationalPatternOperation operation, SenseArgument argument)
	{
		// C# grammar restricts relational patterns to <, <=, >, and >=. Reuse the canonical
		// binary mapping so ordinary comparisons and pattern comparisons cannot drift.
		var @operator = CSharpBinaryOperators[operation.OperatorKind];

		// 稳定化 PatternInput 以避免副作用表达式重复求值
		var targetExpr = GetPatternRefrence(operation, argument);
		targetExpr = StabilizePatternExpression(
			operation,
			targetExpr,
			argument,
			"relational",
			out var initialization,
			cacheMemberAccess: false);

		// 获取右操作数（比较值）
		var right = Translate<Expression>(operation.Value, argument);

		var result = new NonLogicalBinaryExpression(@operator, targetExpr, right);
		return PrependEvaluation(initialization, result);
	}

	/// <summary>
	/// 处理列表模式操作
	/// C# 示例：
	///   list is [1, 2, ..]            // 长度 ≥2 即可
	///   list is [var a, .. var rest]  // 长度 ≥1，rest 运行时就是 slice(1)
	/// 转换结果：
	///   Array.isArray(list) &&
	///   list.length >= 2 &&
	///   list[0] === 1
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitListPattern(IListPatternOperation operation, SenseArgument argument)
	{
		var obj = GetPatternRefrence(operation, argument);
		obj = StabilizePatternExpression(operation, obj, argument, "list", out var listInitialization);
		var hostType = operation.InputType!;
		var isIntrinsicArrayCarrier = hostType.TypeKind == TypeKind.Array;
		var carrierCheck = BuildListPatternCarrierCheck(operation, obj, argument);
		Expression result;
		var lengthExpr = BuildListPatternLengthAccess(operation, obj, argument, isIntrinsicArrayCarrier, hostType);
		var sourceIndexType = operation.IndexerSymbol is IPropertySymbol indexer &&
			indexer.Parameters.Length == 1 && indexer.Parameters[0].Type is INamedTypeSymbol indexType &&
			IsSystemIndexType(indexType) &&
			IsCurrentModuleRuntimeIndexer(indexer)
			? indexType
			: null;
		var usesLengthMultipleTimes = ListPatternUsesLengthMultipleTimes(operation, sourceIndexType is not null);
		var shouldCacheLength = usesLengthMultipleTimes && !IsPureListPatternLengthAccess(operation, isIntrinsicArrayCarrier);
		Expression? lengthInitialization;
		if (shouldCacheLength)
			lengthExpr = StabilizePatternExpression(operation, lengthExpr, argument, "listlen", out lengthInitialization);
		else
			lengthInitialization = null;

		if (operation.Patterns.IsEmpty)
		{
			// 空模式没有 slice，前面的长度访问不可能被缓存。
			var lengthCheck = new NonLogicalBinaryExpression(
				Operator.StrictEquality,
				lengthExpr,
				new NumericLiteral(0, "0")
			);
			result = new LogicalExpression(Operator.LogicalAnd, carrierCheck, lengthCheck);
		}
		else
		{
			// 如果有切片则需要判断长度
			var hasSlice = false;
			var sliceIndex = -1; // 记录切片模式的位置
			for (int i = 0; i < operation.Patterns.Length; i++)
			{
				if (operation.Patterns[i].Kind == OperationKind.SlicePattern)
				{
					hasSlice = true;
					sliceIndex = i;
					break;
				}
			}

			// 长度检查，有切片就用 >=，没有就用 ===
			var fixedLen = hasSlice ? operation.Patterns.Length - 1 : operation.Patterns.Length;
			var lengthCheck = new NonLogicalBinaryExpression(
				hasSlice ? Operator.GreaterThanOrEqual : Operator.StrictEquality,
				lengthExpr,
				new NumericLiteral(fixedLen, fixedLen.ToString())
			);
			result = lengthInitialization is null
				? new LogicalExpression(Operator.LogicalAnd, carrierCheck, lengthCheck)
				: lengthCheck;

			// 模式处理
			for (int i = 0; i < operation.Patterns.Length; i++)
			{
				var pattern = operation.Patterns[i];
				Expression BuildIndexExpression()
				{
					var fromEnd = hasSlice && i > sliceIndex;
					var offset = fromEnd ? operation.Patterns.Length - i : i;
					var value = new NumericLiteral(offset, offset.ToString());
					if (sourceIndexType is not null)
						return BuildIndexValue(pattern, sourceIndexType, value, fromEnd, argument);

					return fromEnd
						? new NonLogicalBinaryExpression(Operator.Subtraction, lengthExpr, value)
						: value;
				}

				if (pattern.Kind == OperationKind.DiscardPattern)
					continue;// 弃元模式忽略
				else if (pattern.Kind == OperationKind.ConstantPattern || pattern.Kind == OperationKind.DeclarationPattern)
				{
					var indexAccess = BuildListPatternIndexerAccess(operation, obj, BuildIndexExpression(), argument, isIntrinsicArrayCarrier, hostType);
					Expression expr;
					if (pattern is IDeclarationPatternOperation declarationPatternOp)
						expr = BuildDeclarationPattern(declarationPatternOp, indexAccess, argument);
					else
					{
						// 为子模式传递 indexAccess 作为 PatternInput
						var patternArg = argument.WithPatternInput(indexAccess);
						expr = Translate<Expression>(pattern, patternArg);
					}

					result = new LogicalExpression(Operator.LogicalAnd, result, expr);
				}
				else if (pattern is ISlicePatternOperation slicePattern)
				{
					// 切片模式需要构建 slice 表达式
					// slice(startIndex, endIndex)
					// - 如果切片在最前面 [.. var rest]: slice(0)
					// - 如果切片在中间 [var a, .. var rest]: slice(1)
					// - 如果切片在中间且后面还有元素 [var a, .. var rest, var last]: slice(1, -1)

					if (slicePattern.Pattern is null or IDiscardPatternOperation)
						continue;

					var sliceExpr = BuildListPatternSliceAccess(
						operation,
						slicePattern,
						obj,
						lengthExpr,
						sliceIndex,
						argument,
						isIntrinsicArrayCarrier,
						hostType);

					// 处理切片模式的子模式（通常是声明模式）
					Expression expr;
					if (slicePattern.Pattern is IDeclarationPatternOperation declarationPatternOp)
					{
						expr = BuildDeclarationPattern(declarationPatternOp, sliceExpr, argument);
					}
					else
					{
						// 其他情况：传递切片表达式作为 PatternInput
						var patternArg = argument.WithPatternInput(sliceExpr);
						expr = Translate<Expression>(slicePattern.Pattern, patternArg);
					}

					result = new LogicalExpression(Operator.LogicalAnd, result, expr);
				}
				else
				{
					// 嵌套列表模式或其他模式
					// 计算索引访问表达式作为 PatternInput
					var indexAccess = BuildListPatternIndexerAccess(operation, obj, BuildIndexExpression(), argument, isIntrinsicArrayCarrier, hostType);
					var patternArg = argument.WithPatternInput(indexAccess);
					var expr = Translate<Expression>(pattern, patternArg);
					result = new LogicalExpression(Operator.LogicalAnd, result, expr);
				}
			}
		}

		if (operation.DeclaredSymbol is not null)
			result = new LogicalExpression(
				Operator.LogicalAnd,
				result,
				BuildPatternDeclaredSymbolAssignment(operation.DeclaredSymbol, obj, operation, argument));

		// A custom Length/Count getter is only valid after the carrier check succeeds. Keep the
		// cache inside the short-circuit RHS so `null is [...]` remains a non-match instead of a
		// JavaScript null dereference, while still reading the getter exactly once for a match.
		// The no-cache path has already joined the carrier and length checks above, preserving its
		// established AST shape for deterministic output.
		if (lengthInitialization is not null)
			result = new LogicalExpression(
				Operator.LogicalAnd,
				carrierCheck,
				PrependEvaluation(lengthInitialization, result));

		return PrependEvaluation(listInitialization, result);
	}

	private static Expression BuildRecursivePatternFallbackMatch(IRecursivePatternOperation operation, Expression targetExpr)
	{
		if (operation.MatchedType?.IsValueType == true &&
			operation.MatchedType.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T &&
			!IsNullableType(operation.InputType))
		{
			return new BooleanLiteral(true, "true");
		}

		return new NonLogicalBinaryExpression(Operator.Inequality, targetExpr, Null);
	}

	private static bool CanUseInOperatorForPropertyExistenceCheck(ITypeSymbol inputType)
	{
		// JavaScript's `in` accepts only objects. Scalar CLR carriers already have a
		// preceding type check, and their mapped member read is the C# property contract.
		return GetMapperType(inputType).Mapper is not (
			TypeMapper.String or
			TypeMapper.Number or
			TypeMapper.Boolean or
			TypeMapper.BigInt);
	}

	private static bool IsRecursivePatternTypeMatchStaticallyTrue(IRecursivePatternOperation operation)
	{
		var inputType = operation.InputType;
		// Exact non-nullable value inputs cannot fail the C# type test. Carrier-backed values still
		// need their inferred runtime discriminator because the carrier is part of the CLR mapping contract.
		return inputType?.IsValueType == true &&
			!IsNullableType(inputType) &&
			!TryGetWhiteListRuntimeValueCarrier(inputType, out _) &&
			SymbolEqualityComparer.Default.Equals(inputType, operation.MatchedType);
	}

	private static bool IsStaticallyCompatibleStructuralPattern(IRecursivePatternOperation operation)
		=> IsStaticallyCompatibleStructuralType(operation, operation.InputType, operation.MatchedType);

	private static bool IsStaticallyCompatibleStructuralType(IOperation operation, ITypeSymbol inputType, ITypeSymbol targetType)
	{
		var compilation = (CSharpCompilation)operation.SemanticModel!.Compilation;
		var conversion = compilation.ClassifyConversion(UnwrapNullableValueType(inputType), targetType);
		return conversion.IsImplicit && (conversion.IsIdentity || conversion.IsReference);
	}

	private Expression BuildListPatternCarrierCheck(IListPatternOperation operation, Expression targetExpr, SenseArgument argument)
	{
		var carrierType = operation.InputType!;
		var mapper = GetMapperType(carrierType).Mapper;
		if (mapper is TypeMapper.Array or TypeMapper.String)
			return CreateTypeMatchExpr(operation, carrierType, targetExpr, context: argument);

		return new NonLogicalBinaryExpression(Operator.Inequality, targetExpr, Null);
	}

	private static bool ListPatternUsesLengthMultipleTimes(IListPatternOperation operation, bool usesSourceIndex)
	{
		var sliceIndex = -1;
		for (var i = 0; i < operation.Patterns.Length; i++)
		{
			if (operation.Patterns[i].Kind == OperationKind.SlicePattern)
			{
				sliceIndex = i;
				break;
			}
		}

		if (sliceIndex < 0)
			return false;

		if (sliceIndex < operation.Patterns.Length - 1 && !usesSourceIndex)
			return true;

		var slicePattern = (ISlicePatternOperation)operation.Patterns[sliceIndex];
		return slicePattern.Pattern is not null &&
			slicePattern.Pattern.Kind != OperationKind.DiscardPattern &&
			slicePattern.SliceSymbol is not IPropertySymbol;
	}

	private bool IsPureListPatternLengthAccess(IListPatternOperation operation, bool isIntrinsicArrayCarrier)
	{
		if (isIntrinsicArrayCarrier)
			return true;

		var lengthSymbol = operation.LengthSymbol!;
		var lookupSymbol = lengthSymbol is IPropertySymbol { GetMethod: not null } property
			? (ISymbol)property.GetMethod!
			: lengthSymbol;

		return TryGetWhiteListValue(WhiteList.Members, lookupSymbol, out _, out var entry) &&
			entry.Op == ECMAScript.Contract.Op.Alias &&
			string.Equals(entry.Value, "length", StringComparison.Ordinal);
	}

	private Expression BuildListPatternLengthAccess(
		IListPatternOperation operation,
		Expression targetExpr,
		SenseArgument argument,
		bool isIntrinsicArrayCarrier,
		ITypeSymbol hostType)
	{
		if (isIntrinsicArrayCarrier)
			return new MemberExpression(targetExpr, new Identifier("length"), computed: false, optional: false);

		return BuildListPatternBoundAccess(
			operation,
			operation.LengthSymbol!,
			targetExpr,
			[],
			argument,
			"list pattern length access",
			hostType);
	}

	private Expression BuildListPatternIndexerAccess(
		IListPatternOperation operation,
		Expression targetExpr,
		Expression indexExpr,
		SenseArgument argument,
		bool isIntrinsicArrayCarrier,
		ITypeSymbol hostType)
	{
		if (isIntrinsicArrayCarrier)
			return new MemberExpression(targetExpr, indexExpr, computed: true, optional: false);

		return BuildListPatternBoundAccess(
			operation,
			operation.IndexerSymbol!,
			targetExpr,
			[indexExpr],
			argument,
			"list pattern index access",
			hostType);
	}

	private Expression BuildListPatternSliceAccess(
		IListPatternOperation listPattern,
		ISlicePatternOperation slicePattern,
		Expression targetExpr,
		Expression lengthExpr,
		int sliceIndex,
		SenseArgument argument,
		bool isIntrinsicArrayCarrier,
		ITypeSymbol hostType)
	{
		var startExpr = new NumericLiteral(sliceIndex, sliceIndex.ToString());
		var elementsAfterSlice = listPattern.Patterns.Length - sliceIndex - 1;

		if (isIntrinsicArrayCarrier)
			return BuildIntrinsicArraySliceAccess(targetExpr, startExpr, elementsAfterSlice);

		var sliceSymbol = slicePattern.SliceSymbol!;
		if (sliceSymbol is IPropertySymbol sliceProperty)
		{
			if (!IsCurrentModuleRuntimeIndexer(sliceProperty))
			{
				return HandleTransformationFailure<Expression>(
					slicePattern,
					$"Range-based slice property '{sliceProperty.OriginalDefinition.ToDisplayString(Format.NameFormat)}' must bind to an emitted source indexer.");
			}

			var rangeType = (INamedTypeSymbol)sliceProperty.Parameters[0].Type;
			var constructor = GetRangeConstructor(rangeType);
			var indexType = (INamedTypeSymbol)constructor.Parameters[0].Type;
			var endExpr = new NumericLiteral(elementsAfterSlice, elementsAfterSlice.ToString());

			// Roslyn passes a start-relative prefix and an end-relative suffix, including ^0.
			// The getter can observe both Index flags, so preserve them independently of Length.
			var start = BuildIndexValue(slicePattern, indexType, startExpr, fromEnd: false, argument);
			var end = BuildIndexValue(slicePattern, indexType, endExpr, fromEnd: true, argument);
			var range = BuildRangeValue(slicePattern, constructor, start, end, argument);
			var getter = BuildListPatternBoundAccess(
				slicePattern,
				sliceProperty,
				targetExpr,
				[range],
				argument,
				"list pattern Range slice access",
				hostType);
			return WithOriginIfMissing(getter, slicePattern);
		}

		// 合法非数组 list pattern 只会绑定为 range indexer 或 Slice method；
		// null 是数组专用形态，已由上面的 intrinsic 分支处理。
		var sliceMethod = (IMethodSymbol)sliceSymbol;

		var sliceArguments = BuildListPatternSliceMethodArguments(
			startExpr,
			lengthExpr,
			sliceIndex,
			elementsAfterSlice);
		return BuildMethodCallExpression(
			slicePattern,
			sliceMethod,
			slicePattern.Syntax,
			slicePattern.SemanticModel,
			targetExpr,
			sliceArguments,
			argument,
			hostType);
	}

	private static Expression BuildIntrinsicArraySliceAccess(Expression targetExpr, Expression startExpr, int elementsAfterSlice)
	{
		var sliceMethod = new MemberExpression(targetExpr, new Identifier("slice"), computed: false, optional: false);
		if (elementsAfterSlice == 0)
		{
			return new CallExpression(
				sliceMethod,
				NodeList.From(startExpr),
				optional: false);
		}

		var endExpr = new NumericLiteral(-elementsAfterSlice, (-elementsAfterSlice).ToString());
		return new CallExpression(
			sliceMethod,
			NodeList.From<Expression>(startExpr, endExpr),
			optional: false);
	}

	private List<Expression> BuildListPatternSliceMethodArguments(
		Expression startExpr,
		Expression lengthExpr,
		int sliceIndex,
		int elementsAfterSlice)
		// A valid C# list pattern binds Slice(int, int); Roslyn rejects every other signature.
		=>
		[
			startExpr,
			BuildListPatternSliceLengthExpression(lengthExpr, sliceIndex, elementsAfterSlice)
		];

	private Expression BuildListPatternSliceLengthExpression(Expression lengthExpr, int sliceIndex, int elementsAfterSlice)
	{
		var fixedElements = sliceIndex + elementsAfterSlice;
		if (fixedElements == 0)
			return lengthExpr;

		var fixedExpr = new NumericLiteral(fixedElements, fixedElements.ToString());
		return new NonLogicalBinaryExpression(Operator.Subtraction, lengthExpr, fixedExpr);
	}

	private Expression BuildListPatternBoundAccess(
		IOperation ownerOperation,
		ISymbol symbol,
		Expression targetExpr,
		List<Expression> arguments,
		SenseArgument argument,
		string usage,
		ITypeSymbol? hostType)
	{
		var lookupSymbol = symbol is IPropertySymbol { GetMethod: not null } propertyForLookup
			? (ISymbol)propertyForLookup.GetMethod!
			: symbol;
		var mapperExpr = GetWhiteListExpression(lookupSymbol, argument, arguments, targetExpr, out var alias, ownerOperation, hostType);
		if (mapperExpr is not null)
			return mapperExpr;

		// Valid list-pattern Length/indexer symbols are property accessors; Slice is a method.
		// Roslyn has already rejected every other symbol kind before lowering reaches this point.
		var method = (IMethodSymbol)lookupSymbol;
		if (method.AssociatedSymbol is IPropertySymbol associatedProperty)
		{
			return BuildListPatternPropertyAccess(
				ownerOperation,
				method,
				associatedProperty,
				targetExpr,
				arguments,
				alias,
				usage,
				hostType ?? associatedProperty.ContainingType);
		}

		return BuildMethodCallExpression(
			ownerOperation,
			method,
			ownerOperation.Syntax,
			ownerOperation.SemanticModel,
			targetExpr,
			arguments,
			argument,
			hostType ?? method.ContainingType);
	}

	private Expression BuildListPatternPropertyAccess(
		IOperation ownerOperation,
		ISymbol lookupSymbol,
		IPropertySymbol property,
		Expression targetExpr,
		List<Expression> arguments,
		string? alias,
		string usage,
		ITypeSymbol? hostType)
	{
		if (arguments.Count == 1)
		{
			if (TryBuildCurrentModuleIndexerGetterCall(property, targetExpr, arguments, out var indexerGetterCall) &&
				indexerGetterCall is not null)
			{
				return indexerGetterCall;
			}

			if (string.IsNullOrEmpty(alias))
				RejectUnsupportedRuntimeFallback(ownerOperation, lookupSymbol, usage, hostType ?? property.ContainingType);

			return new MemberExpression(targetExpr, arguments[0], computed: true, optional: false);
		}

		if (string.IsNullOrEmpty(alias))
			RejectUnsupportedRuntimeFallback(ownerOperation, lookupSymbol, usage, hostType ?? property.ContainingType);

		var propertyName = string.IsNullOrEmpty(alias)
			? Util.GetConfigOrSymbolName(property)
			: alias;
		return new MemberExpression(targetExpr, new Identifier(propertyName!), computed: false, optional: false);
	}

	/// <summary>
	/// 处理切片模式操作
	/// C# 示例：
	/// array is [1, .., 5]                 // 切片模式匹配（条件表达式）
	/// list is [var first, .. var middle, var last] // 切片解构条件
	/// 转换结果：生成 Array.isArray 条件检查，返回布尔值
	/// 符合模式匹配语义：判断是否匹配，而不是提取数据
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitSlicePattern(ISlicePatternOperation operation, SenseArgument argument)
	{
		if (operation.Pattern is null)
			return null;

		return Visit(operation.Pattern, argument);
	}

	/// <summary>
	/// 处理类型模式操作
	/// ITypePatternOperation 是一种仅检查类型的模式，不声明变量。
	/// 结构：
	///   - MatchedType : ITypeSymbol - 要匹配的目标类型
	///   - InputType : ITypeSymbol - 输入类型（继承自 IPatternOperation）
	///   - NarrowedType : ITypeSymbol - 匹配成功后缩窄的类型
	///
	/// 与 IDeclarationPatternOperation 的区别：
	///   - TypePattern: 只检查类型，不声明变量（如 obj is string）
	///   - DeclarationPattern: 检查类型并声明变量（如 obj is string s）
	///
	/// C# 示例：
	///   obj is string           // 类型模式，只检查不声明
	///   value switch { int => ... }  // 类型模式在 switch 表达式中
	/// 转换结果：根据类型生成相应的 JavaScript 类型检查条件
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitTypePattern(ITypePatternOperation operation, SenseArgument argument)
	{
		// ITypePatternOperation 只进行类型检查，不声明变量
		// 使用 MatchedType 而非 InputType，因为我们要检查的是目标类型
		var matchedType = operation.MatchedType;
		var targetExpr = GetPatternRefrence(operation, argument);

		// 稳定化 PatternInput 以避免副作用表达式重复求值
		targetExpr = StabilizePatternExpression(operation, targetExpr, argument, "typepattern", out var initialization);

		// 复用已有的类型匹配表达式生成方法
		// CreateTypeMatchExpr 已正确处理：
		//   - 基本类型映射（string/number/boolean/bigint）
		//   - 引用类型映射（Date/Map/Set/Class）
		//   - 数组类型检查（Array.isArray）
		//   - 可空类型处理（nullable 包含 null 检查）
		var result = CreateTypeMatchExpr(operation, matchedType, targetExpr, context: argument);
		return PrependEvaluation(initialization, result);
	}

	private static bool IsNullableType(ITypeSymbol? type)
		=> type is INamedTypeSymbol namedType && namedType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

	/// <summary>
	/// 获取模式匹配的目标表达式。
	/// 必须通过 SenseArgument.PatternInput 提供目标表达式。
	/// </summary>
	/// <param name="operation">模式相关操作</param>
	/// <param name="context">上下文信息（必须包含 PatternInput）</param>
	/// <returns>目标表达式</returns>
	/// <exception cref="InvalidOperationException">当 PatternInput 未提供时抛出</exception>
	private Expression GetPatternRefrence(IOperation operation, SenseArgument context)
	{
		// 必须提供 PatternInput
		if (context.PatternInput is null)
		{
			var location = operation.Syntax.GetLocation();
			var message = $"模式匹配需要 PatternInput，但未提供。操作类型：{operation.Kind}。请检查调用点是否正确传递了 PatternInput。";
			_report?.Invoke(location, message);
			throw new InvalidOperationException(message);
		}

		return context.PatternInput;
	}

	private static bool IsPurePropertyAccessChain(Expression expression)
		=> expression switch
		{
			Identifier or ThisExpression or Super => true,
			MemberExpression member when !member.Optional &&
				IsPurePropertyAccessChain((Expression)member.Object) &&
				((!member.Computed && member.Property is Identifier) ||
				 (member.Computed && member.Property is Literal)) => true,
			_ => false
		};

	private Expression StabilizePatternExpression(
		IOperation ownerOperation,
		Expression expression,
		SenseArgument argument,
		string slot,
		out Expression? initialization,
		bool cacheMemberAccess = true)
	{
		initialization = null;
		// Member access can invoke a C# getter or a JavaScript Proxy/getter. Only a caller
		// that emits exactly one read may opt out of caching a syntactically stable chain.
		if (!NeedsSingleEvaluationCaching(expression) ||
			(!cacheMemberAccess && IsPurePropertyAccessChain(expression)))
			return expression;

		var tempId = new Identifier(AllocateUniqueName(ownerOperation, argument, LoweringSite.PatternInputCache(slot)));
		argument.AddVarDeclarator(new VariableDeclarator(tempId, null), _recursionDepth);
		initialization = new AssignmentExpression(Operator.Assignment, tempId, expression);
		return tempId;
	}

	private static Expression PrependEvaluation(Expression? initialization, Expression expression)
		=> initialization is null
			? expression
			: new SequenceExpression(NodeList.From<Expression>(initialization, expression));

	/// <summary>
	/// 
	/// </summary>
	/// <param name="operation"></param>
	/// <param name="typeSymbol"></param>
	/// <param name="value"></param>
	/// <param name="context"></param>
	/// <returns></returns>
	private Expression CreateTypeMatchExpr(IOperation operation, ITypeSymbol typeSymbol, Expression value, SenseArgument context)
	{
		// C# 中 `x is T?` 与 `x is T` 判别等价：装箱的 Nullable<T> 在运行时要么是 null（不匹配），
		// 要么就是底层 T 的值。按底层类型判别，避免退化成对不存在的 Nullable 运行时类型做 instanceof。
		if (IsNullableType(typeSymbol))
			typeSymbol = ((INamedTypeSymbol)typeSymbol).TypeArguments[0];

		value = StabilizePatternExpression(operation, value, context, "type", out var initialization);

		var source = ResolveIsTypeSourceOperation(operation);
		var sourceStaticType = source?.Type ?? (operation as IPatternOperation)?.InputType;
		if (typeSymbol is ITypeParameterSymbol typeParameter)
			return PrependEvaluation(initialization,
				BuildErasedTypeParameterMatch(operation, source, sourceStaticType, typeParameter, value));

		// Typed record inputs already carry the CLR contract. Testing an erased
		// object for the same record still requires unavailable nominal identity.
		var structuralInput = (operation as IPatternOperation)?.InputType ?? sourceStaticType;
		if (typeSymbol is INamedTypeSymbol structuralType && IsStructuralType(structuralType) &&
			structuralInput is not null && IsStaticallyCompatibleStructuralType(operation, structuralInput, structuralType))
		{
			var matches = structuralInput.IsValueType && !IsNullableType(structuralInput)
				? (Expression)new BooleanLiteral(true, "true")
				: new NonLogicalBinaryExpression(Operator.StrictInequality, value, Null);
			return PrependEvaluation(initialization, matches);
		}

		// Explicit host scalars describe JS value domains, not CLR boxing identities.
		// In particular, erased host unions must still project Number/BigInt by typeof.
		if (!Util.HasECMAScriptSupportMarker(typeSymbol) &&
			GetMapperType(typeSymbol).Mapper is TypeMapper.Number or TypeMapper.BigInt &&
			sourceStaticType is { } sourceType && (sourceType.SpecialType == SpecialType.System_Object ||
				sourceType.TypeKind is TypeKind.Dynamic or TypeKind.Interface))
		{
			if (source is null)
				return HandleTransformationFailure<Expression>(operation,
					$"Runtime numeric pattern from '{sourceType}' to '{typeSymbol}' cannot distinguish CLR boxing identities inside a nested pattern. Use a statically typed member.");
			var resolved = ResolveBoxedNumericSource(source, operation);
			if (resolved.Type is { IsValueType: true } concrete && !IsNullableType(concrete))
			{
				// Boxing a non-nullable value keeps its statically known CLR type even
				// when the value comes from a call rather than a constant initializer.
				var matches = SymbolEqualityComparer.Default.Equals(concrete, typeSymbol);
				return PrependEvaluation(initialization, new BooleanLiteral(matches, matches ? "true" : "false"));
			}
			if (TryResolveDeterministicRuntimeValue(resolved, out var runtimeType, out _))
				return PrependEvaluation(initialization, new BooleanLiteral(SymbolEqualityComparer.Default.Equals(runtimeType, typeSymbol),
					SymbolEqualityComparer.Default.Equals(runtimeType, typeSymbol) ? "true" : "false"));
			return HandleTransformationFailure<Expression>(operation,
				$"Runtime numeric type test from '{sourceType}' to '{typeSymbol}' cannot distinguish CLR boxing identities on a shared JavaScript scalar carrier. Use a statically typed value.");
		}

		Expression? result;
		if (typeSymbol.IsTupleType || typeSymbol.IsAnonymousType)
			result = new LogicalExpression(
				Operator.LogicalAnd,
				new NonLogicalBinaryExpression(Operator.StrictInequality, value, Null),
				TypeOfExpr(value, CreateStringLiteral("object")));

		else if (TryGetWhiteListRuntimeValueCarrier(typeSymbol, out var runtimeValueCarrier))
		{
			var carrierConstructor = context.BindProjectSourceImportSpecifier(runtimeValueCarrier.Path, runtimeValueCarrier.Name);
			result = InstanceOfExpr(value, carrierConstructor);
		}
		else
		{
			var (mapper, typeName) = GetMapperType(typeSymbol);

			if (typeSymbol.SpecialType == SpecialType.System_Object)
			{
				result = new NonLogicalBinaryExpression(Operator.Inequality, value, Null);
			}
			// Source interfaces have no runtime declaration. Only Roslyn type information
			// can prove their compatibility at an is, pattern, or as use site.
			else if (typeSymbol.TypeKind == TypeKind.Interface && mapper == TypeMapper.Unknown &&
				typeSymbol.DeclaringSyntaxReferences.Length != 0 && !Util.HasECMAScriptSupportMarker(typeSymbol))
			{
				if (!TryFoldSourceInterfaceCheck(operation, typeSymbol, out var folded))
					return HandleTransformationFailure<Expression>(operation,
						$"Cannot prove interface compatibility from '{sourceStaticType?.ToDisplayString() ?? "unknown"}' to '{typeSymbol.ToDisplayString()}'. Use a statically typed value or a supported concrete type test.");
				result = folded == InterfaceTypeCheckFold.NonNullOnly
					? new NonLogicalBinaryExpression(Operator.StrictInequality, value, Null)
					: BuildRuntimeTypeCheckFold(folded, value);
			}
			// Interfaces aliased to Object likewise have no reliable runtime discriminator.
			else if (typeSymbol.TypeKind == TypeKind.Interface && mapper == TypeMapper.Object)
			{
				if (TryEvaluateCompileTimeErasedInterfaceIsTypeCheck(operation, typeSymbol, out var folded))
					result = BuildRuntimeTypeCheckFold(folded, value);
				else
					return HandleTransformationFailure<Expression>(operation, BuildUnsupportedErasedInterfaceIsTypeCheckMessage(operation, typeSymbol));
			}
			// 委托在运行时只是普通函数：typeof 判别对「是否可调用」精确，参数个数与签名不参与判别。
			// 这与数组不判别元素类型、共用 string carrier 的白名单类型族属于同一档擦除取舍。
			else if (typeSymbol.TypeKind == TypeKind.Delegate)
			{
				result = TypeOfExpr(value, CreateStringLiteral("function"));
			}
			else if (mapper == TypeMapper.Object && TryGetWhiteListTypeAlias(typeSymbol, out var runtimeAlias) && runtimeAlias == "Object")
			{
				return HandleTransformationFailure<Expression>(
					operation,
					$"Type '{typeSymbol.OriginalDefinition.ToDisplayString(Jazor.Common.Format.NameFormat)}' uses an erased Object alias without an inferred Jazor.CLR runtime carrier, so its runtime type test cannot be lowered soundly.");
			}
			else
			{
				result = mapper switch
				{
					TypeMapper.String => TypeOfExpr(value, CreateStringLiteral("string")),
					TypeMapper.Number => TypeOfExpr(value, CreateStringLiteral("number")),
					TypeMapper.BigInt => TypeOfExpr(value, CreateStringLiteral("bigint")),
					TypeMapper.Boolean => TypeOfExpr(value, CreateStringLiteral("boolean")),
					TypeMapper.Date => InstanceOfExpr(value, new Identifier("Date")),
					TypeMapper.Map => InstanceOfExpr(value, new Identifier("Map")),
					TypeMapper.Set => InstanceOfExpr(value, new Identifier("Set")),
					TypeMapper.Array => new CallExpression(IsArrayExpr, NodeList.From(value), optional: false),
					TypeMapper.Class => BuildClassTypeMatch(operation, typeSymbol, value, typeName, context),
					_ => null
				};
			}
		}

		if (result is null)
		{
			var mapped = GetMapperType(typeSymbol);
			return HandleTransformationFailure<Expression>(
				operation,
				$"Unsupported type in is-type operation. Target='{typeSymbol.OriginalDefinition.ToDisplayString(Format.NameFormat)}', Mapper='{mapped.Mapper}', RuntimeName='{mapped.TypeName}'.");
		}

		return PrependEvaluation(initialization, result);

		static NonLogicalBinaryExpression TypeOfExpr(Expression target, Literal literal)
		{
			return new NonLogicalBinaryExpression(
				Operator.StrictEquality,
				new NonUpdateUnaryExpression(Operator.TypeOf, target),
				literal
			);
		}

		static NonLogicalBinaryExpression InstanceOfExpr(Expression target, Expression expr)
		{
			return new NonLogicalBinaryExpression(Operator.InstanceOf, target, expr);
		}
	}

	private IOperation ResolveBoxedNumericSource(IOperation source, IOperation useSite)
	{
		var current = source;
		while (true)
		{
			// Unwrap only reference/boxing wrappers. A numeric conversion changes the
			// boxed CLR identity even when both sides use the same JS scalar carrier.
			if (current is IConversionOperation { OperatorMethod: null } conversion &&
				(conversion.Type!.IsReferenceType || conversion.Type.TypeKind == TypeKind.Dynamic))
			{
				current = conversion.Operand;
				continue;
			}
			// Valid C# local initializers without reassignment form an acyclic graph
			// under definite assignment; avoid a speculative provenance/dataflow walk.
			if (current is ILocalReferenceOperation local &&
				TryResolveSingleAssignmentLocalInitializer(local, useSite, out var initializer))
			{
				current = initializer;
				continue;
			}
			return current;
		}
	}

	private enum InterfaceTypeCheckFold
	{
		AlwaysTrue,
		AlwaysFalse,
		NonNullOnly
	}

	private static Expression BuildRuntimeTypeCheckFold(InterfaceTypeCheckFold fold, Expression value)
		=> fold switch
		{
			InterfaceTypeCheckFold.AlwaysTrue => new BooleanLiteral(true, "true"),
			InterfaceTypeCheckFold.AlwaysFalse => new BooleanLiteral(false, "false"),
			_ => new NonLogicalBinaryExpression(Operator.Inequality, value, Null)
		};

	private bool TryEvaluateCompileTimeErasedInterfaceIsTypeCheck(IOperation operation, ITypeSymbol interfaceType, out InterfaceTypeCheckFold result)
		=> TryEvaluateCompileTimeIsTypeCheck(operation, interfaceType, IsRuntimeTypeAssignableToInterface, out result);

	private bool TryFoldSourceInterfaceCheck(IOperation operation, ITypeSymbol target, out InterfaceTypeCheckFold result)
	{
		result = InterfaceTypeCheckFold.AlwaysFalse;
		var compilation = (CSharpCompilation)operation.SemanticModel!.Compilation;
		var source = ResolveIdentityPreservingTypeCheckSource(ResolveIsTypeSourceOperation(operation), operation, compilation);

		if (source?.ConstantValue is { HasValue: true, Value: null })
			return true;
		var patternInput = (operation as IPatternOperation)?.InputType;
		var type = source?.Type ?? patternInput;
		if (type is null)
			return false;
		var underlyingType = IsNullableType(type) ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
		var isCreation = source is IObjectCreationOperation or IAnonymousObjectCreationOperation or IArrayCreationOperation;
		var exact = isCreation ||
			underlyingType.IsValueType && underlyingType.TypeKind != TypeKind.TypeParameter ||
			underlyingType.IsSealed && underlyingType.TypeKind == TypeKind.Class;
		if (!IsAssignable(underlyingType))
		{
			// An earlier pattern in an 'and' can narrow the value beyond the original
			// discriminant's static type. Use Roslyn's input type at this pattern.
			if (!exact && patternInput is not null && IsAssignable(patternInput))
			{
				result = InterfaceTypeCheckFold.NonNullOnly;
				return true;
			}
			// A closed instance of an open generic type may implement the target
			// even when its generic body has no implicit conversion to the target.
			return exact && !underlyingType.AllInterfaces.Any(candidate =>
				SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, target.OriginalDefinition) &&
				(ContainsOpenTypeArgument(candidate) || ContainsOpenTypeArgument(target)));
		}

		// A Nullable<T> construction can still produce null when boxed.
		result = !IsNullableType(type) && (isCreation || type.IsValueType)
			? InterfaceTypeCheckFold.AlwaysTrue
			: InterfaceTypeCheckFold.NonNullOnly;
		return true;

		bool IsAssignable(ITypeSymbol sourceType)
		{
			var binding = compilation.ClassifyConversion(sourceType, target);
			return binding.IsImplicit && (binding.IsIdentity || binding.IsReference || binding.IsBoxing);
		}
	}

	private Expression BuildErasedTypeParameterMatch(
		IOperation operation,
		IOperation? source,
		ITypeSymbol? sourceStaticType,
		ITypeParameterSymbol target,
		Expression value)
	{
		var compilation = (CSharpCompilation)operation.SemanticModel!.Compilation;
		var resolved = ResolveIdentityPreservingTypeCheckSource(source, operation, compilation);
		if (resolved?.ConstantValue is { HasValue: true, Value: null } ||
			resolved is IDefaultValueOperation { Type.IsReferenceType: true })
			return new BooleanLiteral(false, "false");

		var patternInput = (operation as IPatternOperation)?.InputType;
		var resolvedType = resolved?.Type;
		var inputType = new[] { sourceStaticType, resolvedType, patternInput }
			.Distinct(SymbolEqualityComparer.Default)
			.OfType<ITypeSymbol>()
			.FirstOrDefault(ProvesCompatibility);

		// A source of type T (or U constrained to T) already has the right CLR
		// identity whenever it is non-null. Generic annotations erase in JS.
		if (inputType is not null)
			return inputType.IsValueType && !IsNullableType(inputType)
				? new BooleanLiteral(true, "true")
				: new NonLogicalBinaryExpression(Operator.StrictInequality, value, Null);

		var action = operation is IConversionOperation { IsTryCast: true } ? "cast" : "type test";
		return HandleTransformationFailure<Expression>(operation,
			$"Cannot prove generic {action} from '{sourceStaticType?.ToDisplayString() ?? "unknown"}' to erased type parameter '{target.Name}'. Use a value statically assignable to '{target.Name}' or check a supported concrete type.");

		bool ProvesCompatibility(ITypeSymbol input)
		{
			// Boxed Nullable<T> matches T exactly when it has a value.
			var conversion = compilation.ClassifyConversion(UnwrapNullableValueType(input), target);
			return conversion.IsImplicit && (conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing);
		}
	}

	private static IOperation? ResolveIdentityPreservingTypeCheckSource(
		IOperation? source, IOperation useSite, CSharpCompilation compilation)
	{
		while (source is not null)
		{
			// Identity, upcasts and boxing retain the CLR type. Numeric conversions
			// and downcasts must retain their own result type and null behavior.
			if (source is IConversionOperation { OperatorMethod: null, Operand.Type: { } operandType, Type: { } convertedType } conversion)
			{
				var binding = compilation.ClassifyConversion(operandType, convertedType);
				if (binding.IsIdentity || binding.IsImplicit && (binding.IsReference || binding.IsBoxing))
				{
					source = conversion.Operand;
					continue;
				}
			}
			if (source is ILocalReferenceOperation local &&
				TryResolveSingleAssignmentLocalInitializer(local, useSite, out var initializer))
			{
				source = initializer;
				continue;
			}
			break;
		}
		return source;
	}

	private static bool ContainsOpenTypeArgument(ITypeSymbol type)
		=> type switch
		{
			ITypeParameterSymbol => true,
			IArrayTypeSymbol array => ContainsOpenTypeArgument(array.ElementType),
			INamedTypeSymbol named => named.TypeArguments.Any(ContainsOpenTypeArgument) ||
				(named.ContainingType is { } containing && ContainsOpenTypeArgument(containing)),
			_ => false
		};

	/// <summary>
	/// 共用运行时别名的具体类型检查：只在 Roslyn 能证明结果时折叠，否则由调用方保持显式失败。
	/// </summary>
	/// <remarks>
	/// 与擦除接口检查同一策略。区别只是可赋值性按类继承链（含类型实参）判定，
	/// 因此 <c>Task&lt;int&gt;</c> 不会被当成 <c>Task&lt;string&gt;</c> 的证明。
	/// </remarks>
	private bool TryEvaluateCompileTimeSharedAliasIsTypeCheck(IOperation operation, ITypeSymbol targetType, out InterfaceTypeCheckFold result)
		=> TryEvaluateCompileTimeIsTypeCheck(operation, targetType, IsRuntimeTypeAssignableToClass, out result);

	private bool TryEvaluateCompileTimeIsTypeCheck(
		IOperation operation,
		ITypeSymbol targetType,
		Func<ITypeSymbol, ITypeSymbol, bool> isAssignableToTarget,
		out InterfaceTypeCheckFold result)
	{
		result = InterfaceTypeCheckFold.AlwaysFalse;
		var sourceOperation = ResolveIsTypeSourceOperation(operation);
		var resolvedSource = sourceOperation is null
			? null
			: ResolveSingleAssignmentValueSource(sourceOperation, operation);

		if (resolvedSource is not null &&
			TryResolveDeterministicRuntimeValue(resolvedSource, out var runtimeType, out _))
		{
			// null is never an instance of a nominal target type.
			if (runtimeType is null)
			{
				result = InterfaceTypeCheckFold.AlwaysFalse;
				return true;
			}

			var provablyAssignable = isAssignableToTarget(runtimeType, targetType);
			// TryResolveDeterministicRuntimeValue only returns a concrete runtime type for
			// definitely non-null values. Nullable/reference defaults take the null branch above,
			// so this fold must not keep an unreachable non-null guard.
			result = provablyAssignable
				? InterfaceTypeCheckFold.AlwaysTrue
				: InterfaceTypeCheckFold.AlwaysFalse;

			return true;
		}

		// If deterministic runtime value is unavailable, fall back to statically-known
		// input type only. Unprovable scenarios stay explicit unsupported.
		var staticType = resolvedSource?.Type ?? ResolvePatternInputStaticType(operation);
		if (staticType is null || !isAssignableToTarget(staticType, targetType))
			return false;

		result = staticType.IsValueType && !IsNullableType(staticType)
			? InterfaceTypeCheckFold.AlwaysTrue
			: InterfaceTypeCheckFold.NonNullOnly;
		return true;
	}

	private static bool IsRuntimeTypeAssignableToClass(ITypeSymbol runtimeType, ITypeSymbol targetType)
	{
		// C# boxes Nullable<T> as either null or its underlying T; prove the non-null branch against T.
		if (IsNullableType(runtimeType))
			return IsRuntimeTypeAssignableToClass(((INamedTypeSymbol)runtimeType).TypeArguments[0], targetType);

		// 比较构造后的符号，让类型实参参与证明：Task<int> 不能证明 Task<string>。
		for (var current = runtimeType; current is not null; current = current.BaseType)
		{
			if (SymbolEqualityComparer.Default.Equals(current, targetType))
				return true;
		}

		return false;
	}

	private static bool IsRuntimeTypeAssignableToInterface(ITypeSymbol runtimeType, ITypeSymbol interfaceType)
	{
		// C# boxes Nullable<T> as either null or its underlying T. For an interface pattern,
		// prove the non-null branch against T so lowering can retain the required null guard.
		if (IsNullableType(runtimeType))
			return IsRuntimeTypeAssignableToInterface(((INamedTypeSymbol)runtimeType).TypeArguments[0], interfaceType);

		if (SymbolEqualityComparer.Default.Equals(runtimeType, interfaceType))
			return true;

		if (runtimeType is INamedTypeSymbol namedRuntime)
			return namedRuntime.AllInterfaces.Any(candidate =>
				SymbolEqualityComparer.Default.Equals(candidate, interfaceType));

		if (runtimeType is not ITypeParameterSymbol typeParameter)
			return false;

		// Generic constraints are the only runtime contract available for T. Follow T : U
		// chains as Roslyn symbols and stop on cycles instead of guessing from emitted values.
		var pending = new Stack<ITypeParameterSymbol>();
		var visited = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
		pending.Push(typeParameter);
		while (pending.Count > 0)
		{
			foreach (var constraint in pending.Pop().ConstraintTypes)
			{
				if (!visited.Add(constraint))
					continue;

				if (SymbolEqualityComparer.Default.Equals(constraint, interfaceType))
					return true;

				if (constraint is INamedTypeSymbol namedConstraint &&
					namedConstraint.AllInterfaces.Any(candidate =>
						SymbolEqualityComparer.Default.Equals(candidate, interfaceType)))
				{
					return true;
				}

				if (constraint is ITypeParameterSymbol chainedTypeParameter)
					pending.Push(chainedTypeParameter);
			}
		}

		return false;
	}

	private IOperation ResolveSingleAssignmentValueSource(IOperation sourceOperation, IOperation useSiteOperation)
	{
		var current = UnwrapImplicitConversions(sourceOperation);
		var localCycleGuard = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);

		while (current is ILocalReferenceOperation localReference)
		{
			var local = localReference.Local;
			if (!localCycleGuard.Add(local))
				break;

			if (!TryResolveSingleAssignmentLocalInitializer(localReference, useSiteOperation, out var initializerValue))
				break;

			current = UnwrapImplicitConversions(initializerValue);
		}

		return current;
	}

	private static IOperation? ResolveIsTypeSourceOperation(IOperation operation)
	{
		if (operation is IIsTypeOperation isTypeOperation)
			return isTypeOperation.ValueOperand;
		if (operation is IConversionOperation { IsTryCast: true } conversionOperation)
			return conversionOperation.Operand;

		// Only walk through wrappers that preserve the same pattern input (`not` / `and` / `or`).
		// Do not cross recursive/property/list/positional pattern boundaries because they can
		// change the effective input value for child patterns.
		for (var current = operation.Parent; current is not null; current = current.Parent)
		{
			if (current is INegatedPatternOperation or IBinaryPatternOperation)
				continue;

			if (current is IIsPatternOperation isPatternOperation)
				return isPatternOperation.Value;

			// switch-expression arms and switch statement case-clauses also have a single
			// discriminant source that can be used for compile-time provability.
			if (current is ISwitchExpressionArmOperation switchExpressionArm)
				return ((ISwitchExpressionOperation)switchExpressionArm.Parent!).Value;

			if (current is IPatternCaseClauseOperation patternCaseClause)
				return ((ISwitchOperation)((ISwitchCaseOperation)patternCaseClause.Parent!).Parent!).Value;

			return null;
		}

		return null;
	}

	private static ITypeSymbol? ResolvePatternInputStaticType(IOperation operation)
	{
		return operation switch
		{
			IPatternOperation patternOperation => patternOperation.InputType,
			_ => operation.Type
		};
	}

	private string BuildUnsupportedErasedInterfaceIsTypeCheckMessage(IOperation operation, ITypeSymbol interfaceType)
	{
		var sourceOperation = ResolveIsTypeSourceOperation(operation);
		var resolvedSource = sourceOperation is null
			? null
			: ResolveSingleAssignmentValueSource(sourceOperation, operation);
		var sourceType = resolvedSource?.Type ?? ResolvePatternInputStaticType(operation);
		var interfaceTypeName = interfaceType.ToDisplayString(Jazor.Common.Format.NameFormat);

		if (sourceType is null)
			return $"Unsupported interface is-type operation: cannot statically prove source assignability to '{interfaceTypeName}' because the source type is unknown.";

		var sourceTypeName = sourceType.ToDisplayString(Jazor.Common.Format.NameFormat);
		return $"Unsupported interface is-type operation: source static type '{sourceTypeName}' cannot be statically proven assignable to '{interfaceTypeName}'.";
	}

	private bool TryResolveDeterministicRuntimeValue(
		IOperation sourceOperation,
		out ITypeSymbol? runtimeType,
		out bool definitelyNonNull)
	{
		runtimeType = null;
		definitelyNonNull = false;
		var operation = UnwrapImplicitConversions(sourceOperation);

		// Compile-time null constants (null literal / default of reference-like targets).
		if (operation.ConstantValue.HasValue && operation.ConstantValue.Value is null)
			return true;

		switch (operation)
		{
			case IObjectCreationOperation objectCreation:
				runtimeType = objectCreation.Type!;
				definitelyNonNull = true;
				return true;

			case IAnonymousObjectCreationOperation anonymousObjectCreation:
				runtimeType = anonymousObjectCreation.Type!;
				definitelyNonNull = true;
				return true;

			case IArrayCreationOperation arrayCreation:
				runtimeType = arrayCreation.Type!;
				definitelyNonNull = true;
				return true;

			case ILiteralOperation literal when literal.ConstantValue.HasValue:
				runtimeType = literal.Type!;
				definitelyNonNull = true;
				return true;

			case IDefaultValueOperation defaultValue:
				var defaultType = defaultValue.Type!;
				// default(reference-like) -> null
				if (defaultType.IsReferenceType || IsNullableType(defaultType))
					return true;

				// default(non-nullable value-type) keeps concrete runtime type.
				runtimeType = defaultType;
				definitelyNonNull = true;
				return true;

			case IConversionOperation conversion:
				return TryResolveDeterministicRuntimeValue(conversion.Operand, out runtimeType, out definitelyNonNull);
		}

		return false;
	}

	private static bool TryResolveSingleAssignmentLocalInitializer(
		ILocalReferenceOperation localReference,
		IOperation useSiteOperation,
		out IOperation initializerValue)
	{
		initializerValue = null!;

		var local = localReference.Local;
		if (local.DeclaringSyntaxReferences.Length != 1)
			return false;

		if (HasLocalWrite(local, useSiteOperation))
			return false;

		var declarationSyntax = local.DeclaringSyntaxReferences[0].GetSyntax();
		if (localReference.SemanticModel!.GetOperation(declarationSyntax) is not
			IVariableDeclaratorOperation { Initializer.Value: IOperation initializer } declarator)
			return false;

		initializerValue = declarator.Initializer.Value;
		return true;
	}

	private static bool HasLocalWrite(ILocalSymbol local, IOperation useSiteOperation)
	{
		var root = useSiteOperation;
		while (root.Parent is not null)
			root = root.Parent;

		// A lexically later write can reach this check on a subsequent loop iteration.
		// All initializer-based type proofs therefore require an immutable local.
		foreach (var operation in root.Descendants())
		{
			if (WritesToLocal(operation, local))
				return true;
		}

		return false;
	}

	private static bool WritesToLocal(IOperation operation, ILocalSymbol local)
	{
		static bool IsSameLocal(IOperation? target, ILocalSymbol localSymbol)
			=> target switch
			{
				ILocalReferenceOperation localReference => SymbolEqualityComparer.Default.Equals(localReference.Local, localSymbol),
				ITupleOperation tuple => tuple.Elements.Any(element => IsSameLocal(element, localSymbol)),
				IDeclarationExpressionOperation declaration => IsSameLocal(declaration.Expression, localSymbol),
				_ => false
			};

		return operation switch
		{
			IAssignmentOperation assignment => IsSameLocal(assignment.Target, local),
			IIncrementOrDecrementOperation incrementOrDecrement => IsSameLocal(incrementOrDecrement.Target, local),
			IArgumentOperation argument when argument.Parameter?.RefKind is RefKind.Out or RefKind.Ref => IsSameLocal(argument.Value, local),
			_ => false
		};
	}

	private Expression BuildClassTypeMatch(
		IOperation operation,
		ITypeSymbol typeSymbol,
		Expression value,
		string typeName,
		SenseArgument? context)
	{
		if (typeSymbol is INamedTypeSymbol namedType && IsStructuralType(namedType))
		{
			var guidance = operation is IConversionOperation { IsTryCast: true }
				? "Use a typed assignment or explicitly project known data into the record. Use a class when runtime identity is required."
				: "Use a property or positional pattern on a statically typed record, or use a class when runtime identity is required.";
			return HandleTransformationFailure<Expression>(
				operation,
				$"Structural type '{namedType.ToDisplayString(Format.NameFormat)}' uses structural lowering and does not support nominal runtime type checks. {guidance}");
		}

		RejectUnsupportedTypeFallback(operation, typeSymbol, "type checks");

		// 共用运行时别名的类型族（Task/ValueTask 共用 Promise、CLR 异常族共用 Error）无法靠 instanceof 精确过滤。
		// 判定顺序：先按被测操作数的静态类型收窄歧义集，再尝试 Roslyn 编译期折叠，最后才显式失败——
		// 任何一步都不允许为不可判定的检查发射假阳性的 instanceof。
		if (HasAmbiguousRuntimeTypeFilter(
				operation,
				typeSymbol,
				ResolveTypeCheckOperandStaticType(operation),
				out var runtimeAlias,
				out var conflicts))
		{
			if (TryEvaluateCompileTimeSharedAliasIsTypeCheck(operation, typeSymbol, out var folded))
				return BuildRuntimeTypeCheckFold(folded, value);

			return HandleTransformationFailure<Expression>(
				operation,
				BuildAmbiguousRuntimeTypeFilterMessage(typeSymbol, "type checks", runtimeAlias, conflicts));
		}

		var runtimeType = BuildFullTypeName(typeSymbol, context) ?? new Identifier(typeName);
		return new NonLogicalBinaryExpression(Operator.InstanceOf, value, runtimeType);
	}

	/// <summary>
	/// 取被测值的静态类型：优先用 is/as/switch 的单一判别源，模式嵌套时退回该位置的模式输入类型。
	/// </summary>
	private static ITypeSymbol? ResolveTypeCheckOperandStaticType(IOperation operation)
	{
		var sourceOperation = ResolveIsTypeSourceOperation(operation);
		if (sourceOperation is not null)
			return sourceOperation.Type;

		return operation is IPatternOperation patternOperation ? patternOperation.InputType : null;
	}

	/// <summary>
	/// 处理位置式解构子模式
	/// </summary>
	private void ProcessPositionalSubpatterns(
		IRecursivePatternOperation operation,
		INamedTypeSymbol? positionalType,
		Expression targetExpr,
		List<Expression> conditions,
		SenseArgument argument)
	{
		Identifier? deconstructResultId = null;
		if (positionalType is { IsRecord: true } && operation.DeconstructSymbol is IMethodSymbol positionalMethod)
			ValidateStructuralPositionalMembers(operation, positionalType, positionalMethod);
		if (operation.DeconstructSymbol is IMethodSymbol deconstructMethod && !IsStructuralType(positionalType))
		{
			deconstructResultId = new Identifier(AllocateUniqueName(operation, argument, LoweringSite.DeconstructResult()));
			argument.AddVarDeclarator(new VariableDeclarator(deconstructResultId, null), _recursionDepth);

			var deconstructArguments = new List<Expression>(deconstructMethod.Parameters.Length);
			for (var i = 0; i < deconstructMethod.Parameters.Length; i++)
				deconstructArguments.Add(new Identifier("undefined"));

			var callExpr = BuildMethodCallExpression(
				operation,
				deconstructMethod,
				operation.Syntax,
				operation.SemanticModel,
				targetExpr,
				deconstructArguments,
				argument,
				operation.InputType ?? deconstructMethod.ContainingType);

			conditions.Add(new SequenceExpression(NodeList.From<Expression>(
				new AssignmentExpression(Operator.Assignment, deconstructResultId, callExpr),
				new BooleanLiteral(true, "true"))));
		}

		for (int i = 0; i < operation.DeconstructionSubpatterns.Length; i++)
		{
			var subpattern = operation.DeconstructionSubpatterns[i];

			// 跳过弃元模式 _
			if (subpattern.Kind == OperationKind.DiscardPattern)
				continue;

			var propertyExpr = deconstructResultId is not null
				? new MemberExpression(
					deconstructResultId,
					new NumericLiteral(i, i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
					computed: true,
					optional: false)
				: GetPositionalPropertyExpression(operation, positionalType!, targetExpr, i);

			// 处理子模式，传递 propertyExpr 作为 PatternInput
			var subpatternArg = argument.WithPatternInput(propertyExpr);
			Expression? condition;
			if (subpattern is IDeclarationPatternOperation declarationPattern)
			{
				// 声明模式：变量声明（如 var x）
				condition = BuildDeclarationPattern(declarationPattern, propertyExpr, argument);
			}
			else
			{
				// 其他模式：常量、关系等（如 1, > 0）
				// 传递更新后的 PatternInput，让子模式自己处理比较
				condition = Translate<Expression>(subpattern, subpatternArg);
			}

			conditions.Add(condition);
		}
	}

	/// <summary>
	/// 获取位置式解构中指定索引对应的属性访问表达式
	/// </summary>
	private MemberExpression GetPositionalPropertyExpression(
		IRecursivePatternOperation operation,
		INamedTypeSymbol namedType,
		Expression targetExpr,
		int index)
	{
		string propertyName;
		if (namedType.IsTupleType)
		{
			// 元组类型同样遵循统一的 runtime naming 规则，而不是直接透传 CLR 成员名。
			propertyName = GetTupleRuntimeFieldName(namedType.TupleElements[index]);
		}
		else
		{
			// Roslyn has already bound the positional shape to a Deconstruct method. Structural
			// lowering uses that method's parameter only as the compile-time property contract.
			var deconstructMethod = (IMethodSymbol)operation.DeconstructSymbol!;
			ResolveStructuralRuntimeMember(
				namedType,
				deconstructMethod.Parameters[index],
				out _,
				out propertyName,
				out _);
		}

		return new MemberExpression(targetExpr, new Identifier(propertyName), computed: false, optional: false);
	}

	/// <summary>
	/// 处理包含模式匹配的 switch 语句，转换为 IIFE + if-else 链
	/// C# 示例：
	/// switch (obj) {
	///     case string s when s.Length > 0:
	///         Console.WriteLine(s);
	///         break;
	///     case int i when i > 0:
	///         Console.WriteLine(i);
	///         break;
	///     default:
	///         Console.WriteLine("Default");
	///         break;
	/// }
	/// 跨循环/函数控制流使用原函数内 switch；简单路径保留 IIFE + if-else 链。
	/// 普通 goto 由所属标签块分派；模式 switch 内的 goto case/default 保留源码诊断。
	/// </summary>
	private NestedBlockStatement BuildStructuredPatternSwitch(ISwitchOperation operation, SenseArgument argument)
	{
		var context = EnsureScopeContext(operation, argument).EnterScope(operation, ScopeSite.NestedBlock());
		var input = new Identifier(AllocateUniqueName(operation.Value, context, LoweringSite.SwitchPatternInput()));
		var declaration = new VariableDeclaration(VariableDeclarationKind.Const,
			NodeList.From(new VariableDeclarator(input, Translate<Expression>(operation.Value, context))));
		var cases = new List<SwitchCase>();
		foreach (var section in operation.Cases)
		{
			var sectionContext = context.EnterScope(section, ScopeSite.SwitchCaseBody()).WithPatternInput(input);
			var tests = new List<Expression?>();
			foreach (var clause in section.Clauses)
			{
				if (clause.CaseKind == CaseKind.Default)
					tests.Add(null);
				else
				{
					var test = Translate<Expression>(clause, sectionContext);
					tests.Add(clause.CaseKind == CaseKind.SingleValue
						? new NonLogicalBinaryExpression(Operator.StrictEquality, input, test) : test);
				}
			}
			// Case tests execute before the case block is entered. Their bindings and
			// cached property reads must therefore live in the enclosing switch scope.
			foreach (var temporary in sectionContext.FlushVarDeclarator())
				context.AddVarDeclarator(temporary, _recursionDepth);
			var body = new NestedBlockStatement(NodeList.From(MaterializeScopedStatements(sectionContext,
				TranslateOperationsToStatements(section.Body, sectionContext))));
			for (var i = 0; i < tests.Count; i++)
				cases.Add(new SwitchCase(tests[i], i == tests.Count - 1 ? NodeList.From<Statement>(body) : NodeList.Empty<Statement>()));
		}
		return new NestedBlockStatement(NodeList.From(MaterializeScopedStatements(context,
			new Statement[] { declaration, new SwitchStatement(new BooleanLiteral(true, "true"), NodeList.From(cases)) })));
	}

	private CallExpression VisitSwitchPatternMatching(ISwitchOperation operation, SenseArgument argument)
	{
		var discriminant = Translate<Expression>(operation.Value, argument);
		var iifeArg = EnsureScopeContext(operation, argument).EnterEmissionScope(operation, ScopeSite.PatternIife());

		// 创建唯一名称存储 switch 值
		var inputId = new Identifier(AllocateUniqueName(operation.Value, iifeArg, LoweringSite.SwitchPatternInput()));
		var inputVar = new VariableDeclaration(
			VariableDeclarationKind.Const,
			NodeList.From(new VariableDeclarator(inputId, discriminant))
		);

		// 设置 PatternInput 为输入变量
		var caseArg = iifeArg.WithPatternInput(inputId);

		var statements = new List<Statement>();
		for (var caseIndex = 0; caseIndex < operation.Cases.Length; caseIndex++)
		{
			var switchCase = operation.Cases[caseIndex];
			var hasDefault = false;
			// 收集所有条件表达式
			var conditions = new List<Expression>();
			foreach (var clause in switchCase.Clauses)
			{
				if (clause.CaseKind == CaseKind.Default)
					hasDefault = true;
				else
				{
					// 兼容常量 null 模式
					var expr = Translate<Expression>(clause, caseArg);
					if ((clause.CaseKind == CaseKind.SingleValue) ||
						(expr is Literal literal && literal.Kind == TokenKind.NullLiteral))
						expr = new NonLogicalBinaryExpression(Operator.StrictEquality, inputId, expr);

					conditions.Add(expr);
				}
			}

			// 处理 case 体：隔离 scope，变量声明留在 case 块内
			var caseCtx = caseArg.EnterScope(switchCase, ScopeSite.SwitchCaseBody());
			var casePending = TranslatePatternSwitchCaseBodyStatements(switchCase.Body, caseCtx);

			var bodyStatements = MaterializeScopedStatements(caseCtx, casePending);

			if (conditions.Count > 0)
			{
				Expression combinedCondition = conditions[0];
				for (int i = 1; i < conditions.Count; i++)
				{
					combinedCondition = new LogicalExpression(Operator.LogicalOr, combinedCondition, conditions[i]);
				}

				var ifStmt = new IfStatement(combinedCondition, new NestedBlockStatement(NodeList.From(bodyStatements)), null);
				statements.Add(ifStmt);
			}
			else if (hasDefault)
			{
				statements.AddRange(bodyStatements);
			}
		}

		// 构造 IIFE
		statements.Insert(0, inputVar);
		var functionBody = new FunctionBody(NodeList.From(MaterializeScopedStatements(iifeArg, statements)), strict: true);
		var arrowFunction = new ArrowFunctionExpression(
			NodeList.From<Node>(),
			functionBody,
			expression: false,
			async: ContainsAwaitOperation(operation)
		);

		return new CallExpression(arrowFunction, NodeList.From<Expression>(), optional: false);
	}

	private List<Statement> TranslatePatternSwitchCaseBodyStatements(
		IReadOnlyList<IOperation> operations,
		SenseArgument context)
	{
		var pendingStatements = new List<Statement>();
		for (var index = 0; index < operations.Count; index++)
		{
			var operation = operations[index];
			// VisitSwitch routes cross-loop transfers to structured lowering. The only
			// switch-local transfer this IIFE path rewrites is an ordinary break.
			if (operation is IBranchOperation { BranchKind: BranchKind.Break })
			{
				pendingStatements.Add(new ReturnStatement(null));
				continue;
			}

			pendingStatements.Add(Translate<Statement>(operation, context));
		}

		return pendingStatements;
	}

	/// <summary>
	/// 处理声明模式操作
	/// </summary>
	/// <param name="operation">声明模式操作</param>
	/// <param name="value">赋值对象（可选，如果提供则用于类型检查）</param>
	/// <param name="argument">语义上下文（必须包含 PatternInput）</param>
	/// <returns>JavaScript 表达式</returns>
	private Expression BuildDeclarationPattern(IDeclarationPatternOperation operation, Expression? value, SenseArgument argument)
	{
		/*
		有效 - 显式类型声明，MatchedType 非空，DeclaredSymbol 非空：if (obj is string s)，显式指定类型并声明变量
		有效 - 推断类型声明，MatchedType null，DeclaredSymbol 非空：if (obj is var s)，类型推断，声明变量
		有效 - 类型检查，MatchedType 非空，DeclaredSymbol null：if (obj is string)，仅检查类型，不声明变量
		无效，MatchedType null，DeclaredSymbol null：if (obj is )，语法错误：未指定类型，未声明变量
		*/

		// 必须有 PatternInput
		var obj = GetPatternRefrence(operation, argument);

		Expression? typeMatchExpr = null, declaredExpr = null;
		var assignValueExpr = value ?? obj;
		Expression? assignmentInitialization = null;
		if (operation.MatchedType is not null && operation.DeclaredSymbol is not null)
			assignValueExpr = StabilizePatternExpression(operation, assignValueExpr, argument, "declaration", out assignmentInitialization);

		// 存在赋值对象使用赋值对象
		if (operation.MatchedType is not null)
			typeMatchExpr = CreateTypeMatchExpr(operation, operation.MatchedType, assignValueExpr, context: argument);

		if (operation.DeclaredSymbol is not null)
		{
			// 声明模式转换为变量声明
			declaredExpr = BuildPatternDeclaredSymbolAssignment(operation.DeclaredSymbol, assignValueExpr, operation, argument);
		}

		if (typeMatchExpr is not null && declaredExpr is not null)
			return PrependEvaluation(assignmentInitialization, new LogicalExpression(Operator.LogicalAnd, typeMatchExpr, declaredExpr));
		else if (typeMatchExpr is not null)
			return PrependEvaluation(assignmentInitialization, typeMatchExpr);
		else
			return PrependEvaluation(assignmentInitialization, declaredExpr!);
	}

	private Expression BuildPatternDeclaredSymbolAssignment(
		ISymbol declaredSymbol,
		Expression value,
		IOperation operation,
		SenseArgument argument)
	{
		var id = CreatePatternDeclaredSymbolIdentifier(declaredSymbol, operation, argument);
		var assignmentExpr = new AssignmentExpression(Operator.Assignment, id, value);
		return new SequenceExpression(NodeList.From<Expression>(assignmentExpr, new BooleanLiteral(true, "true")));
	}

	private Identifier CreatePatternDeclaredSymbolIdentifier(
		ISymbol declaredSymbol,
		IOperation operation,
		SenseArgument argument)
	{
		var id = declaredSymbol is ILocalSymbol local
			? Host?.RewriteLocalDeclarationIdentifier(local, operation, argument) ?? new Identifier(GetJavaScriptBindingName(declaredSymbol))
			: new Identifier(GetJavaScriptBindingName(declaredSymbol));
		argument.AddVarDeclarator(new VariableDeclarator(id, null), _recursionDepth);
		return id;
	}

}
