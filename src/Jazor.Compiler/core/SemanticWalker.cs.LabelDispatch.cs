using Acornima;
using Acornima.Ast;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Collections.Generic;
using System.Linq;

namespace Jazor.Compiler;

public partial class SemanticWalker
{
    private sealed record LabelDispatch(Identifier State, Identifier Loop, Dictionary<ILabelSymbol, int> Targets);

    private readonly List<LabelDispatch> _labelDispatches = [];
    private readonly List<IOperation> _branchDispatchBoundaries = [];
    private readonly Dictionary<IOperation, Identifier> _dispatchTargetLabels = [];

    // A synthetic switch or loop can capture an unqualified branch. Resolve its
    // authored loop or switch by Roslyn symbol and label the emitted target.
    private Identifier? GetDispatchedBranchLabel(IBranchOperation branch, SenseArgument argument)
    {
        if (_branchDispatchBoundaries.Count == 0)
            return null;

        var crossesDispatcher = false;
        for (var parent = branch.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                break;

            var target = parent switch
            {
                ILoopOperation loop => branch.BranchKind == BranchKind.Continue ? loop.ContinueLabel : loop.ExitLabel,
                ISwitchOperation @switch when branch.BranchKind == BranchKind.Break => @switch.ExitLabel,
                _ => null
            };
            if (SymbolEqualityComparer.Default.Equals(branch.Target, target))
                return crossesDispatcher ? GetDispatchTargetLabel(parent, argument) : null;

            crossesDispatcher |= _branchDispatchBoundaries.Contains(parent);
        }
        return null;
    }

    private Identifier GetDispatchTargetLabel(IOperation target, SenseArgument argument)
    {
        if (!_dispatchTargetLabels.TryGetValue(target, out var label))
        {
            label = new Identifier(AllocateUniqueName(target, argument, LoweringSite.DispatchTargetLabel()));
            _dispatchTargetLabels.Add(target, label);
        }
        return label;
    }

    private Statement LabelDispatchTarget(IOperation target, Statement statement)
    {
        if (!_dispatchTargetLabels.TryGetValue(target, out var label))
            return statement;

        _dispatchTargetLabels.Remove(target);
        return new LabeledStatement(label, statement);
    }

    private List<Statement>? LowerLabelDispatch(IBlockOperation block, SenseArgument context)
    {
        var statements = block.Operations;
        var labels = new Dictionary<ILabelSymbol, int>(SymbolEqualityComparer.Default);
        for (var index = 0; index < statements.Length; index++)
            for (var current = statements[index]; current is ILabeledOperation label; current = label.Operation!)
                labels.Add(label.Label, index);

        if (labels.Count == 0)
            return null;

        var firstDispatched = statements.Length;
        IBranchOperation? firstTransfer = null;
        for (var index = 0; index < statements.Length; index++)
        {
            foreach (var branch in statements[index].DescendantsAndSelf().OfType<IBranchOperation>())
            {
                if (branch.BranchKind != BranchKind.GoTo || !labels.TryGetValue(branch.Target, out var target))
                    continue;
                firstTransfer ??= branch;
                firstDispatched = System.Math.Min(firstDispatched, System.Math.Min(index, target));
            }
        }
        if (firstTransfer is null)
            return null;

        // Each dispatcher entry has fresh lexical storage. Hoisting a source declaration
        // through a jump would change initialization, closure captures, or cleanup.
        var suffixStart = statements[firstDispatched].Syntax.SpanStart;
        if (statements.Any(static statement => statement is IUsingDeclarationOperation) ||
            block.Locals.Any(local => local.Locations.Any(location => location.SourceSpan.Start >= suffixStart)) ||
            statements.Skip(firstDispatched).Any(static statement => statement is ILocalFunctionOperation))
            return HandleTransformationFailure<List<Statement>>(firstTransfer,
                "Goto statements are not supported across block-local declarations or local functions.");

        var prefix = TranslateOperationsToStatements(statements.Take(firstDispatched), context);
        var state = new Identifier(AllocateUniqueName(firstTransfer, context, LoweringSite.LabelDispatch("state")));
        var loop = new Identifier(AllocateUniqueName(firstTransfer, context, LoweringSite.LabelDispatch("loop")));
        var dispatch = new LabelDispatch(state, loop, labels);
        var sections = new List<SwitchCase>();
        var sectionStart = firstDispatched;
        var body = new List<IOperation>();
        _labelDispatches.Add(dispatch);
        _branchDispatchBoundaries.Add(block);
        try
        {
            for (var index = firstDispatched; index < statements.Length; index++)
            {
                var statement = statements[index];
                if (statement is ILabeledOperation && index != sectionStart)
                {
                    AppendSection();
                    sectionStart = index;
                }
                // A source label can still be the target of a named break or continue.
                body.Add(statement);
            }
            AppendSection();
        }
        finally
        {
            _labelDispatches.RemoveAt(_labelDispatches.Count - 1);
            _branchDispatchBoundaries.RemoveAt(_branchDispatchBoundaries.Count - 1);
        }

        // Natural execution falls through to the next segment. A goto first updates the
        // segment, then continues the dispatcher; JavaScript runs any intervening finally.
        prefix.Add(new VariableDeclaration(VariableDeclarationKind.Let,
            NodeList.From(new VariableDeclarator(state, SwitchSectionNumber(firstDispatched)))));
        var select = new SwitchStatement(state, NodeList.From(sections));
        prefix.Add(new LabeledStatement(loop, new WhileStatement(new BooleanLiteral(true, "true"),
            new NestedBlockStatement(NodeList.From<Statement>(select, new BreakStatement(null))))));
        return prefix;

        void AppendSection()
        {
            var lowered = TranslateOperationsToStatements(body, context);
            sections.Add(new SwitchCase(SwitchSectionNumber(sectionStart),
                NodeList.From<Statement>(new NestedBlockStatement(NodeList.From(lowered)))));
            body.Clear();
        }
    }

    private Node VisitLabelTransfer(IBranchOperation branch)
    {
        for (var index = _labelDispatches.Count - 1; index >= 0; index--)
        {
            var dispatch = _labelDispatches[index];
            if (dispatch.Targets.TryGetValue(branch.Target, out var target))
                return BuildDispatchTransfer(branch, dispatch.State, dispatch.Loop, target);
        }

        return HandleTransformationFailure<Node>(branch, "Goto statements are not supported when the target requires control flow outside the enclosing labeled block.");
    }

    private static Node BuildDispatchTransfer(IBranchOperation branch, Identifier state, Identifier loop, int target)
    {
        var select = new NonSpecialExpressionStatement(
            new AssignmentExpression(Operator.Assignment, state, SwitchSectionNumber(target)));
        return new NestedBlockStatement(NodeList.From<Statement>(select, WithOrigin(new ContinueStatement(loop), branch)));
    }
}
