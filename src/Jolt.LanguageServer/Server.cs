using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jazor.Npm;
using Jolt.Compiler;
using Jolt.Project;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Jolt.LanguageServer;

public sealed partial class Server(Stream input, Stream output)
{
    private readonly Transport _transport = new(input, output);
    private readonly ConcurrentDictionary<string, Buffer> _buffers = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _requests = new();
    private string? _root;
    private bool _visualStudioClassifications;
    private bool _refreshSemanticTokens;
    private bool _fileRename;
    private bool _changeAnnotations;
    private bool _diagnosticRelatedInformation;
    private bool _shutdown;

    public static async Task RunStdioAsync(CancellationToken cancellationToken)
    {
        using var input = StdioInput.Open();
        using var output = Console.OpenStandardOutput();
        await new Server(input, output).RunAsync(cancellationToken);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _lifetime = lifetime.Token;
        LanguageFeatures.PrepareEditor();
        var pending = new List<Task>();
        try
        {
            await ReadMessagesAsync();
        }
        finally
        {
            await lifetime.CancelAsync();
            lock (_projectsLock)
                foreach (var project in _projects.Values)
                    project.Declarations.Dispose();
            foreach (var request in _requests.Values)
            {
                try { await request.CancelAsync(); }
                catch (ObjectDisposedException) { }
            }
            await Task.WhenAll(pending);
        }

        async Task ReadMessagesAsync()
        {
            while (await _transport.ReadAsync(cancellationToken) is { } message)
            {
                pending.RemoveAll(task => task.IsCompletedSuccessfully);
                if (!message.TryGetProperty("method", out var methodValue))
                    continue;
                var method = methodValue.GetString()!;
                message.TryGetProperty("params", out var args);
                if (method == "exit")
                    break;

                if (message.TryGetProperty("id", out var id))
                {
                    var request = RespondAsync(id, method, args, cancellationToken);
                    if (method is "initialize" or "shutdown")
                        await request;
                    else
                        pending.Add(request);
                    continue;
                }

                if (method == "$/cancelRequest")
                {
                    if (_requests.TryGetValue(args.GetProperty("id").GetRawText(), out var request))
                    {
                        // A response can remove and dispose this request after lookup.
                        // A late client cancellation already has its intended effect.
                        try { request.Cancel(); }
                        catch (ObjectDisposedException) { }
                    }
                    continue;
                }
                if (!_shutdown)
                    pending.Add(NotifyAsync(method, args, cancellationToken));
            }
        }
    }

    private async Task RespondAsync(JsonElement id, string method, JsonElement args, CancellationToken stopping)
    {
        var key = id.GetRawText();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        if (!_requests.TryAdd(key, request))
            return;
        try
        {
            var result = await RequestAsync(method, args, request.Token);
            request.Token.ThrowIfCancellationRequested();
            await _transport.WriteAsync(new { jsonrpc = "2.0", id, result }, stopping);
        }
        catch (Exception error)
        {
            var code = error switch
            {
                OperationCanceledException => -32800,
                NotSupportedException => -32601,
                ArgumentException => -32602,
                _ => -32603,
            };
            await _transport.WriteAsync(new { jsonrpc = "2.0", id, error = new { code, message = error.Message } }, stopping);
        }
        finally
        {
            _requests.TryRemove(key, out _);
        }
    }

    private async Task<object?> RequestAsync(string method, JsonElement args, CancellationToken cancellationToken)
    {
        if (method == "initialize")
        {
            if (args.TryGetProperty("rootUri", out var uri) && uri.ValueKind == JsonValueKind.String)
                _root = FilePath(uri);
            else if (args.TryGetProperty("workspaceFolders", out var folders) && folders.ValueKind == JsonValueKind.Array &&
                folders.GetArrayLength() == 1)
                _root = FilePath(folders[0].GetProperty("uri"));
            _visualStudioClassifications = args.TryGetProperty("initializationOptions", out var options) &&
                options.ValueKind == JsonValueKind.Object &&
                options.TryGetProperty("visualStudioClassifications", out var classify) && classify.ValueKind == JsonValueKind.True;
            _projectSources = options.ValueKind == JsonValueKind.Object &&
                options.TryGetProperty("projectSources", out var sourceNotifications) && sourceNotifications.ValueKind == JsonValueKind.True;
            _refreshSemanticTokens = args.TryGetProperty("capabilities", out var client) &&
                client.TryGetProperty("workspace", out var workspace) && workspace.TryGetProperty("semanticTokens", out var tokens) &&
                tokens.TryGetProperty("refreshSupport", out var refresh) && refresh.ValueKind == JsonValueKind.True;
            _diagnosticRelatedInformation = client.ValueKind == JsonValueKind.Object &&
                client.TryGetProperty("textDocument", out var textDocument) &&
                textDocument.TryGetProperty("publishDiagnostics", out var publishDiagnostics) &&
                publishDiagnostics.TryGetProperty("relatedInformation", out var relatedInformation) &&
                relatedInformation.ValueKind == JsonValueKind.True;
            if (client.ValueKind == JsonValueKind.Object && client.TryGetProperty("workspace", out var clientWorkspace) &&
                clientWorkspace.TryGetProperty("workspaceEdit", out var edit))
            {
                _fileRename = edit.TryGetProperty("documentChanges", out var changes) && changes.ValueKind == JsonValueKind.True &&
                    edit.TryGetProperty("resourceOperations", out var operations) && operations.EnumerateArray().Any(operation => operation.GetString() == "rename");
                _changeAnnotations = edit.TryGetProperty("changeAnnotationSupport", out var annotations) && annotations.ValueKind == JsonValueKind.Object;
            }
            return new
            {
                capabilities = new
                {
                    positionEncoding = "utf-16",
                    textDocumentSync = new { openClose = true, change = 2, save = true },
                    completionProvider = new { triggerCharacters = new[] { "<", " ", ".", "@", "#", "\"", ":" }, resolveProvider = true },
                    hoverProvider = true,
                    definitionProvider = true,
                    referencesProvider = true,
                    renameProvider = new { prepareProvider = true },
                    documentFormattingProvider = true,
                    documentRangeFormattingProvider = true,
                    codeActionProvider = new { codeActionKinds = new[] { "quickfix" } },
                    signatureHelpProvider = new { triggerCharacters = new[] { "(", "," } },
                    semanticTokensProvider = new
                    {
                        legend = new { tokenTypes = SemanticTokens.Legend(_visualStudioClassifications), tokenModifiers = Array.Empty<string>() },
                        full = true,
                        range = true,
                    },
                },
                serverInfo = new { name = "Jolt" },
            };
        }
        if (method == "shutdown")
        {
            _shutdown = true;
            return null;
        }
        if (_shutdown || method is not ("textDocument/completion" or "completionItem/resolve" or "textDocument/hover" or "textDocument/definition" or
            "textDocument/references" or "textDocument/prepareRename" or "textDocument/rename" or
            "textDocument/formatting" or "textDocument/rangeFormatting" or "textDocument/codeAction" or
            "textDocument/signatureHelp" or "textDocument/semanticTokens/full" or "textDocument/semanticTokens/range"))
            throw new NotSupportedException(method);

        // The client asks for quick fixes as soon as the caret moves, even before
        // it has received any diagnostics. There is no action to bind in that case.
        if (method == "textDocument/codeAction" && args.GetProperty("context").GetProperty("diagnostics").GetArrayLength() == 0)
            return Array.Empty<object>();

        var resolve = method == "completionItem/resolve";
        JsonElement completionData = default;
        if (resolve && (!args.TryGetProperty("data", out completionData) || completionData.ValueKind != JsonValueKind.Object))
            return args;
        var path = FilePath(resolve ? completionData.GetProperty("uri") : args.GetProperty("textDocument").GetProperty("uri"));
        _buffers.TryGetValue(path, out var requestedBuffer);
        if (resolve && completionData.GetProperty("version") is { ValueKind: JsonValueKind.Number } version &&
            requestedBuffer?.Version != version.GetInt32())
            return args;
        var project = ProjectFor(path);
        var authorPath = Path.GetRelativePath(project.Directory, path).Replace('\\', '/');
        var import = method == "textDocument/completion" && requestedBuffer is not null && IsJazor(path)
            ? LanguageFeatures.FindNpmImportTarget(requestedBuffer.Text, Offset(requestedBuffer.Text, args.GetProperty("position")), authorPath)
            : null;
        if (import?.Scope == "Npm.")
        {
            // Every public subpath starts with its dependency's namespace. The root list is complete before TS or Roslyn starts.
            var packages = File.Exists(Path.Combine(project.Directory, "package.json"))
                ? NpmValueMetadataProvider.ListPackageNames(project.Directory) : [];
            return import.Completions(packages);
        }
        var completionOffset = method == "textDocument/completion" && requestedBuffer is not null
            ? Offset(requestedBuffer.Text, args.GetProperty("position")) : 0;
        var priority = import is null && completionOffset > 0 && IsMemberPosition(requestedBuffer!.Text, completionOffset)
            ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        var versioned = GetProject(project, priority?.Task);
        if (versioned.Declarations is { } declarations && requestedBuffer is not null)
        {
            var offset = completionOffset;
            if (resolve && completionData.TryGetProperty("snapshotId", out var sourceId))
            {
                ProjectSnapshot? early = null;
                lock (_projectsLock)
                    if (versioned.FocusedDocuments.TryGetValue(authorPath, out var focused) && focused.IsCompletedSuccessfully &&
                        focused.Result is { } available && sourceId.GetInt64() == available.Id)
                        early = available;
                if (early is null && declarations.IsCompletedSuccessfully && sourceId.GetInt64() == declarations.Result.Id)
                    early = declarations.Result;
                if (early?.Analysis.Documents.FirstOrDefault(item => PathEquals(item.Document.Path, authorPath)) is { } origin)
                    return await TryRespondAsync(early, origin);
            }
            else if (method == "textDocument/completion" && import is null && !versioned.Input.IsCompleted)
            {
                if (!declarations.IsCompleted && priority is not null)
                {
                    try
                    {
                        var focused = FocusedDocumentAsync(project, versioned, authorPath);
                        if (await Task.WhenAny((Task)focused, declarations, versioned.Input).WaitAsync(cancellationToken) == focused &&
                            await focused is { } candidate &&
                            await TryRespondAsync(candidate, candidate.Analysis.Documents[0]) is { } focusedCompletion)
                            return focusedCompletion;
                    }
                    finally
                    {
                        priority.TrySetResult();
                    }
                }
                if (await Task.WhenAny(declarations, versioned.Input).WaitAsync(cancellationToken) == declarations &&
                    await declarations is { } complete &&
                    complete.Analysis.Documents.FirstOrDefault(item => PathEquals(item.Document.Path, authorPath)) is { } declared &&
                    await TryRespondAsync(complete, declared) is { } completion)
                    return completion;
            }

            async Task<object?> TryRespondAsync(ProjectSnapshot view, JoltProjectedDocument author)
            {
                var code = new LanguageFeatures(author, view.Analysis, view.Workspace, view.Directory, view.Id);
                var response = resolve ? await code.ResolveCompletionAsync(args, completionData, cancellationToken)
                    : code.BoundCodeMemberCompletions(offset, requestedBuffer.Version, cancellationToken);
                if (!IsCurrent(project, versioned) || !_buffers.TryGetValue(path, out var current) || current != requestedBuffer)
                    throw new OperationCanceledException("The author document changed while handling the request.");
                return response;
            }
        }
        var snapshot = await versioned.Input.WaitAsync(cancellationToken);
        var resolveNpmTag = resolve && completionData.TryGetProperty("npmTag", out _);
        var initialSnapshotId = snapshot.Id;
        if (snapshot.Npm is { IsCompletedSuccessfully: true } ready)
            snapshot = ready.Result;
        if (resolve && (!completionData.TryGetProperty("snapshotId", out var snapshotId) ||
            !snapshotId.TryGetInt64(out var id) || id != snapshot.Id && !(resolveNpmTag && id == initialSnapshotId)))
            return args;
        JoltProjectedDocument? FindDocument(ProjectSnapshot current) =>
            current.Analysis.Documents.FirstOrDefault(item => PathEquals(item.Document.Path, authorPath));
        var document = FindDocument(snapshot);
        if (resolveNpmTag && snapshot.NpmComponents is { } componentMetadata &&
            await componentMetadata.WaitAsync(cancellationToken) is { } resolvedContracts)
            snapshot = snapshot with { Workspace = snapshot.Workspace with { Options = snapshot.Workspace.Options with { NpmComponents = resolvedContracts } } };
        if (method == "textDocument/completion" && requestedBuffer is not null)
        {
            var offset = Offset(requestedBuffer.Text, args.GetProperty("position"));
            if (import is not null)
            {
                if (!IsCurrent(project, versioned) || !_buffers.TryGetValue(path, out var buffer) || buffer != requestedBuffer)
                    throw new OperationCanceledException("The author document changed while handling the request.");
                return import.Completions(snapshot.Workspace.Packages.Concat(snapshot.Workspace.Exports.Keys).Concat(snapshot.Workspace.ValueExports.Keys));
            }
            if (snapshot.Npm is { } pending && document is not null && snapshot.NpmImports.Contains(document.Document.Path))
            {
                var required = LanguageFeatures.CompletionMetadata(document, requestedBuffer.Text, offset, cancellationToken);
                if (required == LanguageFeatures.NpmMetadataKind.TagNames && snapshot.NpmCatalog is { } catalogs &&
                    await catalogs.WaitAsync(cancellationToken) is { } exports)
                    snapshot = snapshot with { Workspace = snapshot.Workspace with { Exports = exports } };
                else if (required == LanguageFeatures.NpmMetadataKind.Component && snapshot.NpmComponents is { } components &&
                    await components.WaitAsync(cancellationToken) is { } contracts)
                    snapshot = snapshot with { Workspace = snapshot.Workspace with { Options = snapshot.Workspace.Options with { NpmComponents = contracts } } };
                else if (required != LanguageFeatures.NpmMetadataKind.None)
                {
                    // Component attributes and npm value members need their bound declarations.
                    snapshot = await pending.WaitAsync(cancellationToken);
                    document = FindDocument(snapshot);
                }
            }
        }
        if (document is null)
            return resolve ? args : null;
        var text = SourceText.From(document.Document.Source);
        var features = new LanguageFeatures(document, snapshot.Analysis, snapshot.Workspace, snapshot.Directory, snapshot.Id);
        var result = method switch
        {
            "textDocument/semanticTokens/full" => await features.ClassifyAsync(new TextSpan(0, text.Length), _visualStudioClassifications, cancellationToken),
            "textDocument/semanticTokens/range" => await features.ClassifyAsync(ReadRange(text, args.GetProperty("range")), _visualStudioClassifications, cancellationToken),
            "completionItem/resolve" => await features.ResolveCompletionAsync(args, completionData, cancellationToken),
            "textDocument/formatting" => await features.FormatAsync(new TextSpan(0, text.Length), args.GetProperty("options"), cancellationToken),
            "textDocument/rangeFormatting" => await features.FormatAsync(ReadRange(text, args.GetProperty("range")), args.GetProperty("options"), cancellationToken),
            "textDocument/codeAction" => features.CodeActions(args.GetProperty("context"), ReadRange(text, args.GetProperty("range")),
                requestedBuffer?.Version, cancellationToken),
            "textDocument/references" or "textDocument/prepareRename" or "textDocument/rename" =>
                await features.RefactorAsync(method, Offset(text, args.GetProperty("position")),
                    method == "textDocument/references" && args.GetProperty("context").GetProperty("includeDeclaration").GetBoolean(),
                    method == "textDocument/rename" ? args.GetProperty("newName").GetString() : null, _fileRename, _changeAnnotations,
                    documentPath => _buffers.TryGetValue(documentPath, out var buffer) ? buffer.Version : null, cancellationToken),
            _ => await GetPositionResultAsync(),
        };
        _buffers.TryGetValue(path, out var currentBuffer);
        if (requestedBuffer != currentBuffer || !IsCurrent(project, versioned))
            throw new OperationCanceledException("The author document changed while handling the request.");
        return result;

        async Task<object?> GetPositionResultAsync()
        {
            var offset = Offset(text, args.GetProperty("position"));
            var local = await features.GetAsync(method, offset, cancellationToken, requestedBuffer?.Version);
            if (local is not null || snapshot.Npm is not { } loading || !snapshot.NpmImports.Contains(document.Document.Path) ||
                method is not ("textDocument/hover" or "textDocument/definition" or "textDocument/signatureHelp"))
                return local;
            var required = LanguageFeatures.NavigationMetadata(document, offset, method);
            if (required == LanguageFeatures.NpmMetadataKind.None)
                return null;
            // A component contract already contains its upstream locations and docs, independently of C# value binding.
            if (required == LanguageFeatures.NpmMetadataKind.Component && snapshot.NpmComponents is { } components &&
                await components.WaitAsync(cancellationToken) is { } contracts)
            {
                var workspace = snapshot.Workspace with { Options = snapshot.Workspace.Options with { NpmComponents = contracts } };
                return await new LanguageFeatures(document, snapshot.Analysis, workspace, snapshot.Directory, snapshot.Id)
                    .GetAsync(method, offset, cancellationToken, requestedBuffer?.Version);
            }
            var complete = await loading.WaitAsync(cancellationToken);
            var bound = FindDocument(complete);
            return bound is null ? null : await new LanguageFeatures(bound, complete.Analysis, complete.Workspace, complete.Directory, complete.Id)
                .GetAsync(method, offset, cancellationToken, requestedBuffer?.Version);
        }
    }

    private async Task NotifyAsync(string method, JsonElement args, CancellationToken stopping)
    {
        try
        {
            var affected = new HashSet<ProjectState>();
            switch (method)
            {
                case "textDocument/didOpen":
                {
                    var doc = args.GetProperty("textDocument");
                    var path = FilePath(doc.GetProperty("uri"));
                    // Package declarations are read from disk. F12 opens them as
                    // TypeScript buffers but does not change the project's inputs.
                    if (IsInstalledPackageDocument(path))
                        return;
                    var content = doc.GetProperty("text").GetString()!;
                    _buffers[path] = new(SourceText.From(content), doc.GetProperty("version").GetInt32());
                    var project = IsJazor(path) ? ProjectFor(path) : null;
                    affected.UnionWith(Invalidate(path));
                    if (project is not null)
                    {
                        lock (_projectsLock)
                            if (project.Sources is null)
                                GetProject(project, openedSource: new(Path.GetRelativePath(project.Directory, path).Replace('\\', '/'), content));
                    }
                    break;
                }
                case "textDocument/didChange":
                {
                    var doc = args.GetProperty("textDocument");
                    var path = FilePath(doc.GetProperty("uri"));
                    var version = doc.GetProperty("version").GetInt32();
                    if (!_buffers.TryGetValue(path, out var buffer) || version <= buffer.Version)
                        return;
                    var text = buffer.Text;
                    foreach (var change in args.GetProperty("contentChanges").EnumerateArray())
                    {
                        var newText = change.GetProperty("text").GetString()!;
                        if (change.TryGetProperty("range", out var range))
                        {
                            var span = TextSpan.FromBounds(Offset(text, range.GetProperty("start")), Offset(text, range.GetProperty("end")));
                            text = text.WithChanges(new TextChange(span, newText));
                        }
                        else
                            text = SourceText.From(newText);
                    }
                    _buffers[path] = new(text, version);
                    affected.UnionWith(Invalidate(path));
                    break;
                }
                case "textDocument/didClose":
                {
                    var uri = args.GetProperty("textDocument").GetProperty("uri");
                    var path = FilePath(uri);
                    if (!_buffers.TryRemove(path, out _))
                        return;
                    affected.UnionWith(Invalidate(path));
                    if (IsJazor(path))
                        await PublishAsync(uri.GetString()!, null, [], stopping);
                    break;
                }
                case "textDocument/didSave":
                    // Saved TypeScript declarations are read from disk by the npm provider.
                    affected.UnionWith(Invalidate(FilePath(args.GetProperty("textDocument").GetProperty("uri")), fileSystem: true));
                    break;
                case "workspace/didChangeWatchedFiles":
                    foreach (var change in args.GetProperty("changes").EnumerateArray())
                    {
                        var path = FilePath(change.GetProperty("uri"));
                        // An SDK running alongside the editor can stage its own .mjs tooling in the same project.
                        if (IsMetadataResource(path))
                            continue;
                        affected.UnionWith(Invalidate(path, fileSystem: true));
                        if (Path.GetFileName(path) == "package.json")
                            foreach (var buffer in _buffers.Keys.Where(open => IsJazor(open) && IsWithin(Path.GetDirectoryName(path)!, open)))
                                affected.Add(ProjectFor(buffer));
                    }
                    break;
                default:
                    return;
            }
            await ValidateChangesAsync(affected, stopping);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
        }
    }

    private static bool IsMemberPosition(SourceText text, int offset)
    {
        while (offset > 0 && Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsIdentifierPartCharacter(text[offset - 1]))
            offset--;
        if (offset > 0 && text[offset - 1] == '@')
            offset--;
        return offset > 0 && text[offset - 1] == '.';
    }

    private static bool IsInstalledPackageDocument(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("node_modules", PathComparer);

    private async Task ValidateChangesAsync(IEnumerable<ProjectState> affected, CancellationToken stopping)
    {
        try
        {
            await Task.WhenAll(affected.Select(ValidateAsync));

            async Task ValidateAsync(ProjectState project)
            {
                using var validation = CancellationTokenSource.CreateLinkedTokenSource(stopping, _lifetime);
                lock (_projectsLock)
                {
                    project.Validation?.Cancel();
                    project.Validation = validation;
                }
                try
                {
                    await ValidateProjectAsync(project, validation.Token);
                }
                finally
                {
                    lock (_projectsLock)
                        if (project.Validation == validation)
                            project.Validation = null;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
        }
    }

    private async Task ValidateProjectAsync(ProjectState project, CancellationToken cancellationToken)
    {
        await Task.Delay(125, cancellationToken);
        var buffers = _buffers.ToArray().Where(entry => IsJazor(entry.Key) && IsWithin(project.Directory, entry.Key) &&
            PathEquals(ProjectDirectory(entry.Key), project.Directory)).ToArray();
        if (buffers.Length == 0)
            return;
        var versioned = GetProject(project);
        var snapshot = await versioned.Input.WaitAsync(cancellationToken);
        if (snapshot.Npm is { } npm)
        {
            if (!npm.IsCompletedSuccessfully)
                await PublishProject(snapshot, buffers, project, versioned, cancellationToken);
            snapshot = await npm.WaitAsync(cancellationToken);
        }
        await PublishProject(snapshot, buffers, project, versioned, cancellationToken);
        bool refresh;
        lock (_projectsLock)
            refresh = _refreshSemanticTokens && project.Version == versioned &&
                snapshot.NpmIdentity is { } ready && project.ClassifiedNpm != ready;
        if (refresh)
        {
            await _transport.WriteAsync(new { jsonrpc = "2.0", id = "jolt:semanticTokens:" + Interlocked.Increment(ref _serverRequestId),
                method = "workspace/semanticTokens/refresh" }, cancellationToken);
            lock (_projectsLock)
                project.ClassifiedNpm = snapshot.NpmIdentity;
        }
    }

    private async Task PublishProject(ProjectSnapshot snapshot, IEnumerable<KeyValuePair<string, Buffer>> documents, ProjectState project,
        VersionedProject versioned, CancellationToken cancellationToken)
    {
        var diagnostics = snapshot.Workspace.Diagnostics.Concat(snapshot.Analysis.Diagnostics)
            .Select(diagnostic => (Diagnostic: diagnostic, Primary: diagnostic.Location.GetMappedLineSpan())).ToArray();
        foreach (var entry in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrent(project, versioned) || !_buffers.TryGetValue(entry.Key, out var buffer) || buffer != entry.Value)
                continue;
            var result = new List<object>();
            var published = new HashSet<(string, string, LinePositionSpan, string)>();
            foreach (var (diagnostic, primary) in diagnostics)
            {
                if (!primary.IsValid)
                    continue;
                var primaryPath = Path.GetFullPath(primary.Path, snapshot.Directory);
                if (PathEquals(primaryPath, entry.Key))
                {
                    if ((snapshot.Npm is null || !snapshot.NpmImports.Contains(primary.Path) || diagnostic.Id != "JOLT1001") &&
                        published.Add((diagnostic.Id, primaryPath, primary.Span, diagnostic.GetMessage())))
                        result.Add(PublishedDiagnostic(diagnostic, primary, diagnostic.GetMessage()));
                    continue;
                }
                // The compiler attaches the consuming component when a source dependency fails.
                if (diagnostic.AdditionalLocations is not [var ownerLocation])
                    continue;
                var owner = ownerLocation.GetMappedLineSpan();
                if (!owner.IsValid || !PathEquals(Path.GetFullPath(owner.Path, snapshot.Directory), entry.Key))
                    continue;
                string relativePath = Path.GetRelativePath(snapshot.Directory, primaryPath);
                string message = $"{diagnostic.GetMessage()} ({relativePath}:{primary.StartLinePosition.Line + 1})";
                var related = _diagnosticRelatedInformation
                    ? new[] { new { location = new { uri = new Uri(primaryPath).AbsoluteUri, range = Range(primary.Span) }, message = diagnostic.GetMessage() } }
                    : null;
                result.Add(PublishedDiagnostic(diagnostic, owner, message, related));
            }
            if (snapshot.Npm is not null && snapshot.NpmImports.Contains(Path.GetRelativePath(snapshot.Directory, entry.Key).Replace('\\', '/')))
                result.Add(new { range = Range(new LinePositionSpan(default, default)), severity = 3,
                    code = "JOLT1018", source = "Jolt", message = "Loading npm declarations." });
            await PublishAsync(new Uri(entry.Key).AbsoluteUri, buffer.Version, result.ToArray(), cancellationToken);
        }
    }

    private static LspDiagnostic PublishedDiagnostic(Diagnostic diagnostic, FileLinePositionSpan span, string message, object? related = null) =>
        new(Range(span.Span), diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => 1,
            DiagnosticSeverity.Warning => 2,
            DiagnosticSeverity.Info => 3,
            _ => 4,
        }, diagnostic.Id, "Jolt", message, related);

    private sealed record LspDiagnostic(object Range, int Severity, string Code, string Source, string Message,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? RelatedInformation);

    private Task PublishAsync(string uri, int? version, object[] diagnostics, CancellationToken cancellationToken) =>
        _transport.WriteAsync(new { jsonrpc = "2.0", method = "textDocument/publishDiagnostics", @params = new { uri, version, diagnostics } }, cancellationToken);

    private static bool IsMetadataResource(string path)
    {
        for (var directory = Path.GetDirectoryName(path); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            var name = Path.GetFileName(directory);
            if ((QueryDirectory(name, "vue-metadata-") || QueryDirectory(name, "npm-metadata-")) &&
                PathEquals(Path.GetFileName(Path.GetDirectoryName(directory)), ".jazor"))
                return true;
        }
        return false;

        static bool QueryDirectory(string name, string prefix) =>
            name.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(name.AsSpan(prefix.Length), "N", out _);
    }

    private string ProjectDirectory(string path)
    {
        string? projectRoot = null;
        string? solutionRoot = null;
        for (var directory = Directory.GetParent(path); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "package.json")))
                return directory.FullName;
            if (directory.Exists)
            {
                if (projectRoot is null && directory.EnumerateFiles("*.csproj").Any())
                    projectRoot = directory.FullName;
                if (solutionRoot is null && (directory.EnumerateFiles("*.slnx").Any() || directory.EnumerateFiles("*.sln").Any()))
                    solutionRoot = directory.FullName;
            }
            if (PathEquals(directory.FullName, _root))
                return projectRoot ?? directory.FullName;
        }
        return projectRoot ?? solutionRoot ?? Path.GetDirectoryName(path)!;
    }

    private static string FilePath(JsonElement uri)
    {
        var value = uri.GetString()!;
        const string localFilePrefix = "file:///";
        var driveIndex = localFilePrefix.Length;
        // VS Code escapes the drive separator. Uri recognizes a DOS path only with a literal colon.
        if (OperatingSystem.IsWindows() && value.StartsWith(localFilePrefix, StringComparison.OrdinalIgnoreCase) &&
            value.Length > driveIndex + 4 && char.IsAsciiLetter(value[driveIndex]) && value[driveIndex + 4] == '/' &&
            value.AsSpan(driveIndex + 1, 3).Equals("%3A", StringComparison.OrdinalIgnoreCase))
            value = value[..(driveIndex + 1)] + ":" + value[(driveIndex + 4)..];

        return Path.GetFullPath(new Uri(value).LocalPath);
    }

    internal static bool PathEquals(string? left, string? right) =>
        string.Equals(left, right, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static int Offset(SourceText text, JsonElement position)
    {
        var line = text.Lines[position.GetProperty("line").GetInt32()];
        return line.Start + Math.Clamp(position.GetProperty("character").GetInt32(), 0, line.Span.Length);
    }

    private static TextSpan ReadRange(SourceText text, JsonElement range) =>
        TextSpan.FromBounds(Offset(text, range.GetProperty("start")), Offset(text, range.GetProperty("end")));

    internal static object Range(LinePositionSpan span) => new
    {
        start = new { line = span.Start.Line, character = span.Start.Character },
        end = new { line = span.End.Line, character = span.End.Character },
    };

    private sealed record Buffer(SourceText Text, int Version);
}
