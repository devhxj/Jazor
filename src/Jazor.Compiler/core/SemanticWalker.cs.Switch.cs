// File: SemanticWalker.cs.Switch.cs
// Purpose: Lowers switch statements and switch expressions into JavaScript branching AST.
// 负责 discriminant 单次求值、arm/case 顺序和表达式位置的 IIFE/temporary 协议。
using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Jazor.Compiler;

/// <summary>
/// 负责把 switch 语句和 switch expression 降为 JavaScript 分支结构。
/// </summary>
/// <remarks>
/// switch expression 需要保留“选中一个结果”的表达式形态，必要时使用稳定临时变量或 IIFE；
/// switch 语句则保留控制流和 break 语义。两者都不能通过重复翻译输入表达式来换取简单输出。
/// </remarks>
public partial class SemanticWalker
{
	private sealed record SwitchDispatch(
		ISwitchOperation Operation, Identifier State, Identifier Loop, Dictionary<ILabelSymbol, int> Targets);

	private SwitchDispatch? _switchDispatch;

	/// <summary>
	/// 处理 switch 语句操作
	/// C# 示例：
	/// switch (value) {
	///     case 1:
	///         DoOne();
	///         break;
	///     case 2:
	///         DoTwo();
	///         break;
	///     default:
	///         DoDefault();
	///         break;
	/// }
	/// 转换结果：
	/// - 常量 case: 转换为 JavaScript 的 switch 语句
	/// - 模式 case: 简单路径使用 IIFE；return/await/yield/跨循环转移保留为原函数内 switch
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitSwitch(ISwitchOperation operation, SenseArgument argument)
	{
		// 检测是否包含模式匹配 case
		var hasPatternCase = operation.Cases
			.Any(x=>x.Clauses.Any(y=>y.CaseKind == CaseKind.Pattern));

		var firstTransfer = operation.Descendants().OfType<IBranchOperation>()
			.FirstOrDefault(branch => IsSwitchTransfer(branch) && ReferenceEquals(FindEnclosingSwitch(branch), operation));
		if (firstTransfer is not null)
		{
			if (hasPatternCase)
				return RejectSwitchTransfer(firstTransfer);
			return LabelDispatchTarget(operation, BuildSwitchDispatch(operation, argument, firstTransfer));
		}

		// 模式匹配根据控制流选择结构化 switch 或简单 IIFE。
		if (hasPatternCase)
		{
			// A synthetic function cannot carry return/await/yield/loop transfers across
			// its boundary. Keep these statements in the authored function's control flow.
			// A nested switch-local break must retain a real switch target. JavaScript's
			// default clause also defers fallback until all case tests have been tried.
			if (operation.Cases.Take(operation.Cases.Length - 1).Any(section => section.Clauses.Any(clause => clause.CaseKind == CaseKind.Default)) ||
				operation.Cases.Any(section => section.Clauses.Length > 1 &&
					section.Clauses.Any(clause => clause.CaseKind == CaseKind.Default)) ||
				OperationTree.ContainsOperation(operation, child =>
					child is IBranchOperation { BranchKind: BranchKind.Break } @break &&
					@break.Parent is not ISwitchCaseOperation &&
					SymbolEqualityComparer.Default.Equals(@break.Target, operation.ExitLabel)) ||
				OperationTree.ContainsOperation(operation, static child => child is IReturnOperation or IAwaitOperation ||
				child is IBranchOperation { BranchKind: BranchKind.Continue or BranchKind.GoTo } ||
				child.Syntax is Microsoft.CodeAnalysis.CSharp.Syntax.BreakStatementSyntax { Name: not null }))
				return LabelDispatchTarget(operation, BuildStructuredPatternSwitch(operation, argument));
			return VisitSwitchPatternMatching(operation, argument);
		}

		// 否则转换为传统的 switch 语句
		return LabelDispatchTarget(operation, VisitSwitchTraditional(operation, argument));
	}

	private static bool IsSwitchTransfer(IBranchOperation branch)
		=> branch.Syntax.IsKind(SyntaxKind.GotoCaseStatement) || branch.Syntax.IsKind(SyntaxKind.GotoDefaultStatement);

	private static ISwitchOperation? FindEnclosingSwitch(IBranchOperation branch)
	{
		for (var parent = branch.Parent; parent is not null; parent = parent.Parent)
		{
			if (parent is ISwitchOperation @switch)
				return @switch;
			if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
				break;
		}
		return null;
	}

	private Statement BuildSwitchDispatch(ISwitchOperation operation, SenseArgument argument, IBranchOperation firstTransfer)
	{
		// Each case dispatches into a fresh lexical block. Storage carried across sections
		// would need to outlive that block, so reject the jump at the authored goto.
		var localSections = new Dictionary<ILocalSymbol, ISwitchCaseOperation>(SymbolEqualityComparer.Default);
		foreach (var section in operation.Cases)
		{
			foreach (var variable in section.Descendants().OfType<IVariableDeclaratorOperation>())
				localSections[variable.Symbol] = section;
			foreach (var local in section.Descendants().OfType<ILocalReferenceOperation>())
				if (local.IsDeclaration)
					localSections[local.Local] = section;
		}

		foreach (var section in operation.Cases)
		{
			if (section.Descendants().OfType<ILocalReferenceOperation>().Any(local =>
					localSections.TryGetValue(local.Local, out var owner) && owner != section))
				return HandleTransformationFailure<Statement>(firstTransfer,
					"Goto case/default requires local variables scoped to one section.");
		}

		var context = EnsureScopeContext(operation, argument).EnterScope(operation, ScopeSite.NestedBlock());
		var state = new Identifier(AllocateUniqueName(operation.Value, context, LoweringSite.SwitchDispatch("state")));
		var loop = new Identifier(AllocateUniqueName(operation.Value, context, LoweringSite.SwitchDispatch("loop")));
		var discriminant = Translate<Expression>(operation.Value, context);
		var targets = new Dictionary<ILabelSymbol, int>(SymbolEqualityComparer.Default);
		var selection = new List<SwitchCase>();
		var sections = new List<SwitchCase>();
		for (var index = 0; index < operation.Cases.Length; index++)
		{
			var section = operation.Cases[index];
			foreach (var clause in section.Clauses)
			{
				if (clause.Label is { } label)
					targets.Add(label, index);
				var test = clause.CaseKind == CaseKind.Default ? null : Translate<Expression>(clause, context);
				var select = new NonSpecialExpressionStatement(new AssignmentExpression(Operator.Assignment, state, SwitchSectionNumber(index)));
				selection.Add(WithOrigin(new SwitchCase(test, NodeList.From<Statement>(select, new BreakStatement(null))), clause));
			}
		}

		var previous = _switchDispatch;
		_switchDispatch = new SwitchDispatch(operation, state, loop, targets);
		_branchDispatchBoundaries.Add(operation);
		try
		{
			for (var index = 0; index < operation.Cases.Length; index++)
			{
				var section = operation.Cases[index];
				var sectionContext = context.EnterScope(section, ScopeSite.SwitchCaseBody());
				var body = MaterializeScopedStatements(sectionContext, TranslateOperationsToStatements(section.Body, sectionContext));
				var block = WithOrigin(new NestedBlockStatement(NodeList.From(body)), section);
				sections.Add(new SwitchCase(SwitchSectionNumber(index), NodeList.From<Statement>(block)));
			}
		}
		finally
		{
			_switchDispatch = previous;
			_branchDispatchBoundaries.RemoveAt(_branchDispatchBoundaries.Count - 1);
		}

		// Select once, then dispatch by the Roslyn-bound section, even across JS finally.
		// An authored switch break exits the inner switch and reaches the synthetic loop break.
		var dispatch = new SwitchStatement(state, NodeList.From(sections));
		var reenter = new LabeledStatement(loop, new WhileStatement(new BooleanLiteral(true, "true"),
			new NestedBlockStatement(NodeList.From<Statement>(dispatch, new BreakStatement(null)))));
		var declaration = new VariableDeclaration(VariableDeclarationKind.Let,
			NodeList.From(new VariableDeclarator(state, null)));
		var selectSection = new SwitchStatement(discriminant, NodeList.From(selection));
		return new NestedBlockStatement(NodeList.From(MaterializeScopedStatements(context,
			new Statement[] { declaration, selectSection, reenter })));
	}

	private static NumericLiteral SwitchSectionNumber(int index)
		=> new(index, index.ToString(CultureInfo.InvariantCulture));

	private Node VisitSwitchTransfer(IBranchOperation branch)
	{
		if (_switchDispatch is not { } dispatch ||
			!ReferenceEquals(dispatch.Operation, FindEnclosingSwitch(branch)) ||
			!dispatch.Targets.TryGetValue(branch.Target, out var index))
			return RejectSwitchTransfer(branch);

		return BuildDispatchTransfer(branch, dispatch.State, dispatch.Loop, index);
	}

	private Node RejectSwitchTransfer(IBranchOperation branch)
		=> HandleTransformationFailure<Node>(branch,
			"Goto statements are not supported in this switch. Goto case/default requires a constant-only switch.");

	/// <summary>
	/// 处理传统的 switch 语句（常量 case）
	/// </summary>
	private SwitchStatement VisitSwitchTraditional(ISwitchOperation operation, SenseArgument argument)
	{
		// A successful Roslyn switch binding always supplies an expression-valued discriminant.
		var discriminant = Translate<Expression>(operation.Value, argument);

		var cases = new List<SwitchCase>();
		foreach (var switchCase in operation.Cases)
		{
			var tests = new List<Expression?>();
			var consequent = new List<Statement>();

			// 处理case条件
			foreach (var clause in switchCase.Clauses)
			{
				// 特殊处理 default case clause：需要添加 null 到 tests 列表
				if (clause.CaseKind == CaseKind.Default)
					tests.Add(null);  // null 表示 default case
				else
					Translate(tests, clause, argument, null);
			}
			
			// 处理case体
			consequent.AddRange(TranslateOperationsToStatements(switchCase.Body, argument));

			// 为每个 test 值创建一个 SwitchCase。
			// C# 的 case label 共享同一个 body 时，语句应挂在最后一个 label 上，
			// 这样 case 2/case 3 直接命中时也能落到真实 body，而不是跳空后继续穿透。
			for (int i = 0; i < tests.Count; i++)
			{
				var testExpr = tests[i];
				var statements = i == tests.Count - 1 ? consequent : [];
				cases.Add(new SwitchCase(testExpr, NodeList.From(statements)));
			}
		}

		return new SwitchStatement(discriminant, NodeList.From(cases));
	}

	/// <summary>
	/// 处理 switch 默认 case 子句操作
	/// 转换结果：实际处理在VisitSwitch中完成，此处不处理
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitDefaultCaseClause(IDefaultCaseClauseOperation operation, SenseArgument argument)
	{
		// 默认case子句转换为switch语句中的default case
		// 在JavaScript中，default case的test为null（表示没有条件）
		// 在VisitSwitch方法中，当遇到CaseKind.Default时会设置tests.Add(null)
		// 所以这个方法实际上不需要返回任何具体的AST节点
		// 它的调用主要用于遍历语法树，实际处理在VisitSwitch中完成
		// 返回null，因为实际处理在VisitSwitch中完成
		return null;
	}

	/// <summary>
	/// 处理 switch case 操作
	/// C# 示例：
	/// switch (value) {
	///     case 1:
	///         DoSomething();
	///         break;
	/// }
	/// 转换结果：转换为 if-else 链的一部分
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitSwitchCase(ISwitchCaseOperation operation, SenseArgument argument)
	{
		// 将switch case转换为if-else链
		var clauses = operation.Clauses;

		var statements = new List<Statement>();
		foreach (var clause in clauses)
		{
			Translate(statements, clause, argument);
		}

		// 如果有body操作，添加到语句中
		statements.AddRange(TranslateOperationsToStatements(operation.Body, argument));

		// A successfully bound switch section cannot fall through empty. Every valid section
		// therefore contributes at least one lowered statement (including a terminating break).
		return new NestedBlockStatement(NodeList.From(statements));
	}

	/// <summary>
	/// 处理单值 case 子句操作
	/// C# 示例：
	/// switch (value) {
	///     case 42:
	///         DoSomething();
	///         break;
	/// }
	/// </summary>
	/// <param name="operation">当前访问的operation</param>
	/// <param name="argument">用于存放当前operation内部需要的全局变量定义</param>
	/// <returns>Acornima的ESTree的Node</returns>
	public override Node? VisitSingleValueCaseClause(ISingleValueCaseClauseOperation operation, SenseArgument argument)
	{
		return Translate<Expression>(operation.Value, argument);
	}
}
