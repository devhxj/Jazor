using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;

namespace Jolt.Syntax;

public static class JoltTree
{
    // 同一棵不可变语法树可用于 npm 发现、投影和多次编辑器请求。记录副本单独索引，
    // 这样带有新 Nodes 或 InlineTemplates 的快照不会继承旧结果。
    private static readonly ConditionalWeakTable<JoltDocument, ReadOnlyCollection<JoltElement>> DocumentElements = new();

    public static IEnumerable<JoltElement> Elements(JoltDocument document)
        => DocumentElements.GetValue(document, static current => Array.AsReadOnly(
            Elements(current.Nodes.Concat(current.InlineTemplates.SelectMany(template => template.Children))).ToArray()));

    public static IEnumerable<JoltElement> Elements(IEnumerable<JoltNode> nodes)
        => Descendants(nodes).OfType<JoltElement>();

    public static IEnumerable<JoltNode> Descendants(IEnumerable<JoltNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var descendant in Descendants(Children(node)))
                yield return descendant;
        }
    }

    private static IEnumerable<JoltNode> Children(JoltNode node) => node switch
    {
        JoltElement element => element.Children,
        JoltIf conditional => conditional.Then.Concat(conditional.Else),
        JoltForEach loop => loop.Children,
        JoltFor loop => loop.Children,
        JoltSwitch selection => selection.Sections,
        JoltSwitchSection section => section.Children,
        JoltBlock block => block.Children,
        _ => [],
    };
}
