using Acornima;
using Acornima.Ast;

namespace Jazor.Compiler;

/// <summary>Builds callable multicast values and mutable event storage from the same invocation-entry protocol.</summary>
internal static class EventDelegateProtocol
{
    // The synthetic property carries callback/receiver pairs across accessor calls, snapshots,
    // and module imports. The callable value remains usable by ordinary delegate invocation.
    private const string Entries = """
        const entriesOf = (handler, receiver = null) =>
            handler == null ? [] : handler.$jazorEventEntries ?? [[handler, receiver]];
        """;

    private const string LastMatch = """
        const lastMatch = (list, entries) => {
            if (!entries.length) return -1;
            for (let index = list.length - entries.length; index >= 0; index--) {
                if (entries.every(([callback, target], offset) =>
                    list[index + offset][0] === callback && list[index + offset][1] === target))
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
                    result = handler.apply(receiver ?? undefined, args);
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
            : Call("(storage, handler, receiver) => {" + Entries + LastMatch + """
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
            : Call("(left, right) => {" + Entries + LastMatch + MakeDelegate + """
                if (left == null || right == null) return left;
                const entries = entriesOf(right);
                const list = entriesOf(left);
                const index = lastMatch(list, entries);
                if (index < 0) return left;
                return makeDelegate(list.slice(0, index).concat(list.slice(index + entries.length)));
                }
                """, left, right);

    private static CallExpression Call(string template, params Expression[] arguments)
        => new(new Parser().ParseExpression(template), NodeList.From(arguments), optional: false);
}
