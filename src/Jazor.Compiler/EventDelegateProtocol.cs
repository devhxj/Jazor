using Acornima;
using Acornima.Ast;

namespace Jazor.Compiler;

/// <summary>Builds callable multicast values and mutable event storage from the same invocation-entry protocol.</summary>
internal static class EventDelegateProtocol
{
    // The synthetic property carries callback/receiver pairs across accessor calls, snapshots,
    // and module imports. The callable value remains usable by ordinary delegate invocation.
    private const string Entries = """
        const entriesOf = (handler, receiver) =>
            handler == null ? [] : handler.$jazorEventEntries ?? [[handler, receiver ?? undefined]];
        """;

    private const string MatchesAt = """
        const matchesAt = (list, entries, index) => entries.every(([callback, target], offset) =>
            list[index + offset][0] === callback && list[index + offset][1] === target);
        """;

    private const string LastMatch = """
        const lastMatch = (list, entries) => {
            if (!entries.length) return -1;
            for (let index = list.length - entries.length; index >= 0; index--) {
                if (matchesAt(list, entries, index))
                    return index;
            }
            return -1;
        };
        """;

    private const string MakeDelegate = """
        const makeDelegate = entries => {
            if (!entries.length) return null;
            const delegate = (...args) => {
                let result;
                for (const [handler, receiver] of entries)
                    result = handler.apply(receiver, args);
                return result;
            };
            delegate.$jazorEventEntries = entries;
            return delegate;
        };
        """;

    public static Expression RestoreHandler(Expression handler, Expression receiver)
        => Call("(handler, receiver) => {" + Entries + MakeDelegate + """
            return receiver == null ? handler : makeDelegate(entriesOf(handler, receiver));
            }
            """, handler, receiver);

    public static Expression UpdateEventStorage(bool adds, Expression storage, Expression handler, Expression receiver)
        => adds
            ? Call("(storage, handler, receiver) => {" + Entries + """
                for (const entry of entriesOf(handler, receiver)) storage.push(entry);
                }
                """, storage, handler, receiver)
            : Call("(storage, handler, receiver) => {" + Entries + MatchesAt + LastMatch + """
                const entries = entriesOf(handler, receiver);
                const index = lastMatch(storage, entries);
                if (index >= 0) storage.splice(index, entries.length);
                }
                """, storage, handler, receiver);

    public static Expression Snapshot(Expression storage)
        => Call("storage => {" + MakeDelegate + "return makeDelegate(storage.slice());}", storage);

    public static Expression Combine(bool adds, Expression left, Expression right)
        => adds
            ? Call("(left, right) => {" + Entries + MakeDelegate + """
                if (left == null) return right;
                if (right == null) return left;
                return makeDelegate(entriesOf(left).concat(entriesOf(right)));
                }
                """, left, right)
            : Call("(left, right) => {" + Entries + MatchesAt + LastMatch + MakeDelegate + """
                if (left == null || right == null) return left;
                const entries = entriesOf(right);
                const list = entriesOf(left);
                const index = lastMatch(list, entries);
                if (index < 0) return left;
                return makeDelegate(list.slice(0, index).concat(list.slice(index + entries.length)));
                }
                """, left, right);

    public static Expression Equal(Expression left, Expression right)
        => Call("(left, right) => {" + Entries + MatchesAt + """
            if (left === right) return true;
            const list = entriesOf(left);
            const entries = entriesOf(right);
            return list.length === entries.length && matchesAt(list, entries, 0);
            }
            """, left, right);

    public static Expression KeepMethodIdentity(Expression bound, Expression callback, Expression receiver)
        => Call("""
            (bound, callback, receiver) => {
                bound.$jazorEventEntries = [[callback, receiver]];
                return bound;
            }
            """, bound, callback, receiver);

    public static Expression BindSavedMethodGroup(Expression receiver, Expression member, bool computed)
        => Call("""
            (receiver, key) => {
                const callback = receiver[key];
                const bound = callback.bind(receiver);
                bound.$jazorEventEntries = [[callback, receiver]];
                return bound;
            }
            """, receiver, computed ? member : JavaScriptAstFactory.CreateStringLiteral(((Identifier)member).Name));

    public static Expression BindMethodGroup(Expression receiver, Expression member, bool computed)
        => JavaScriptAstFactory.CreateSingleEvaluationArrowInvocation(
            [("$delegateReceiver", receiver)],
            targets => RestoreHandler(new MemberExpression(targets[0], member, computed, optional: false), targets[0]));

    private static CallExpression Call(string template, params Expression[] arguments)
        => new(new Parser().ParseExpression(template), NodeList.From(arguments), optional: false);
}
