using System.Runtime.CompilerServices;
using System.Text.Json;
using Jolt.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Jolt.Compiler;

internal sealed class JoltDevCompilation : IAsyncDisposable
{
    private (JoltSource[] Sources, JoltCompileOptions Options, JoltCompileResult Result, JoltProjectCompiler.DevSnapshot? Snapshot)? _previous;
    private bool _restoreSnapshot;
    private CancellationTokenSource? _warmupStop;
    private Task<JoltProjectCompiler.DevSnapshot?>? _warmup;
    internal JoltProjectCompiler.DevSnapshot? Snapshot => _previous?.Snapshot;
    internal JoltCompileResult? LastSuccessfulResult => _previous?.Result;

    internal void UseVerifiedBuild(IReadOnlyList<JoltSource> sources, JoltCompileOptions options, JoltCompileResult result)
    {
        _previous = (sources.ToArray(), options, result, null);
        _restoreSnapshot = true;
    }

    internal void WarmVerifiedBuild()
    {
        if (!_restoreSnapshot || _previous is not { } previous || _warmup is not null)
            return;

        // Vite starts this before its serial file watcher. The background work
        // owns only the verified inputs and publishes its result through the task.
        _warmupStop = new CancellationTokenSource();
        var token = _warmupStop.Token;
        _warmup = Task.Run(() => JoltProjectCompiler.RestoreDevSnapshot(previous.Sources, previous.Options, token), token);
    }

    public ValueTask DisposeAsync() => StopWarmupAsync();

    private async ValueTask StopWarmupAsync()
    {
        if (_warmup is not { } warmup)
            return;

        using var stop = _warmupStop!;
        _warmup = null;
        _warmupStop = null;
        await stop.CancelAsync().ConfigureAwait(false);
        // A superseding full build or shutdown discards this speculative result.
        await ((Task)warmup).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    internal async Task<JoltCompileResult> CompileAsync(IEnumerable<JoltSource> sources, JoltCompileOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = sources.ToArray();
        if (_previous is { } previous && current.Length == previous.Sources.Length && SameOptions(previous.Options, options))
        {
            var changes = previous.Sources.Zip(current).Where(pair => pair.First != pair.Second).Take(2).ToArray();
            if (changes.Length == 0)
                return previous.Result;
            if (changes is [{ First: var before, Second: var after }] && before.Path == after.Path &&
                IsStaticEdit(before, after, parseOptions: JoltProjectCompiler.ProjectParseOptions(options)))
            {
                if (_restoreSnapshot)
                {
                    // The first eligible edit can join the in-flight restore or reuse its result.
                    if (_warmup is { } warmup)
                    {
                        try
                        {
                            previous.Snapshot = await warmup.WaitAsync(cancellationToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            await StopWarmupAsync().ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        previous.Snapshot = JoltProjectCompiler.RestoreDevSnapshot(previous.Sources, previous.Options, cancellationToken);
                    }
                    _previous = previous;
                    _restoreSnapshot = false;
                }
                if (previous.Snapshot is { } baseline &&
                    await baseline.TryUpdateAsync(after, options, previous.Result, cancellationToken).ConfigureAwait(false) is { } update)
                {
                    _previous = (current, options, update.Result, update.Snapshot);
                    return update.Result;
                }
            }
        }

        await StopWarmupAsync().ConfigureAwait(false);
        JoltProjectCompiler.DevSnapshot? snapshot = null;
        var result = await JoltProjectCompiler.CompileAsync(current, options, cancellationToken, value => snapshot = value).ConfigureAwait(false);
        if (!result.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            _previous = (current, options, result, snapshot);
            _restoreSnapshot = false;
        }
        return result;
    }

    internal static bool SameOptions(JoltCompileOptions left, JoltCompileOptions right) =>
        left.RootNamespace == right.RootNamespace && left.Router == right.Router &&
        left.VueSourceRootRelative == right.VueSourceRootRelative &&
        (left.References ?? []).SequenceEqual(right.References ?? []) &&
        SameMetadata(left.NpmComponents ?? [], right.NpmComponents ?? []) &&
        SameMetadata(left.NpmValues, right.NpmValues) && SameMetadata(left.VueComponents, right.VueComponents) &&
        left.CSharpSources.SequenceEqual(right.CSharpSources) &&
        left.ProjectSources.SequenceEqual(right.ProjectSources) &&
        left.ProjectDefines.SequenceEqual(right.ProjectDefines);

    private static bool SameMetadata<T>(IReadOnlyList<T> left, IReadOnlyList<T> right) =>
        left.SequenceEqual(right) || JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right);

    internal static bool IsStaticEdit(JoltSource before, JoltSource after, CSharpParseOptions? parseOptions)
    {
        if (JoltProjectImports.IsImportsFile(after.Path)) return false;
        var start = 0;
        var oldEnd = before.Content.Length;
        var newEnd = after.Content.Length;
        while (start < oldEnd && start < newEnd && before.Content[start] == after.Content[start]) start++;
        while (oldEnd > start && newEnd > start && before.Content[oldEnd - 1] == after.Content[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }
        var oldText = FindLiteral(before, TextSpan.FromBounds(start, oldEnd), parseOptions);
        var newText = FindLiteral(after, TextSpan.FromBounds(start, newEnd), parseOptions);
        // Both parsers must place the whole edit inside the same literal with
        // unchanged boundaries outside the edit. Reject whitespace-only nodes.
        return oldText is { } old && newText is { } next && old.Span.Start == next.Span.Start &&
            old.Span.End - oldEnd == next.Span.End - newEnd &&
            !string.IsNullOrWhiteSpace(old.Text) && !string.IsNullOrWhiteSpace(next.Text);
    }

    private static JoltText? FindLiteral(JoltSource source, TextSpan edit, CSharpParseOptions? parseOptions)
    {
        var document = JoltProjectImports.ParseDocument(source, parseOptions);
        foreach (var element in JoltTree.Elements(document.Nodes))
        {
            if (element.Name is "slot" or "template") continue;
            foreach (var attribute in element.Attributes)
                if (attribute.Kind == JoltAttributeKind.Markup && attribute.Name != "Context" &&
                    attribute.Value is [JoltText text] && text.Span.Contains(edit))
                    return text;
            foreach (var text in element.Children.OfType<JoltText>())
                if (text.Span.Contains(edit)) return text;
        }
        return null;
    }

    // A module's two maps are immutable. Index their source names once for as
    // long as that module is alive, including when edits switch between files.
    private static readonly ConditionalWeakTable<JoltModule, string[]> MapSources = new();

    internal static bool ReferencesSource(JoltModule module, string path)
    {
        var leaf = Path.GetFileName(path.Replace('\\', '/'));
        return MapSources.GetValue(module, static item =>
            Sources(item.SourceMap).Concat(Sources(item.TypeScriptSourceMap)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
            .Contains(leaf, StringComparer.OrdinalIgnoreCase);

        static IEnumerable<string> Sources(string? encoded)
        {
            if (encoded is null) yield break;
            using var map = JsonDocument.Parse(encoded);
            foreach (var source in map.RootElement.GetProperty("sources").EnumerateArray())
            {
                var name = Path.GetFileName(source.GetString()!.Replace('\\', '/'));
                yield return name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
            }
        }
    }
}
