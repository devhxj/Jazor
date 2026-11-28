using System.Text.Json;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Jazor.Npm;

internal static class NpmBuildProjection
{
    internal static async Task<int> RunGeneratorAsync(string request, string outputPath,
        CancellationToken cancellationToken)
    {
        using var input = new StringReader(request);
        var manifest = input.ReadLine()!;
        var store = input.ReadLine();
        var packages = NpmValueMetadataProvider.ListPackageNames(Path.GetDirectoryName(manifest)!);
        var requests = new List<NpmSourceRequest>();
        while (input.ReadLine() is { } ns)
        {
            var member = input.ReadLine();
            requests.Add(new(ns, member is { Length: > 0 } ? member : null, Location.None));
        }

        var failures = new List<NpmEditorProjectionError>();
        // Keep the diagnostics and partial source together, away from native tool logs.
        var source = await ResolveAsync(manifest, packages, requests, string.IsNullOrEmpty(store) ? null : store,
            (request, message) => failures.Add(new(request.NpmNamespace, request.MemberName, message)), cancellationToken, includeEditorLinks: true);
        var response = new NpmEditorProjectionResult(source, failures.ToArray());
        await File.WriteAllTextAsync(outputPath, JsonSerializer.Serialize(response), cancellationToken);
        return 0;
    }

    internal static async Task<int> RunAsync(string inputsFile, TextWriter diagnostics, CancellationToken cancellationToken)
    {
        try
        {
            var requestLines = await File.ReadAllLinesAsync(inputsFile, cancellationToken);
            var inputs = requestLines.Select(line => line.Split('|', 2))
                .ToLookup(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
            var project = inputs["project"].Single();
            var output = inputs["output"].Single();
            var noImports = inputs["no-imports"].SingleOrDefault();
            if (noImports is not null)
                File.Delete(noImports);
            LanguageVersionFacts.TryParse(inputs["language"].Single(), out var language);
            var defines = inputs["define"].SelectMany(value => value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries));
            var options = new CSharpParseOptions(language, preprocessorSymbols: defines);
            var paths = inputs["source"].ToArray();
            var texts = new SourceText[paths.Length];
            var trees = new SyntaxTree?[paths.Length];
            for (var i = 0; i < paths.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var stream = File.OpenRead(paths[i]);
                texts[i] = SourceText.From(stream, checksumAlgorithm: SourceHashAlgorithm.Sha256);
            }
            SyntaxTree Tree(int index) => trees[index] ??= CSharpSyntaxTree.ParseText(texts[index], options, paths[index], cancellationToken);
            var sources = Enumerable.Range(0, paths.Length).Select(Tree);
            var cacheFile = inputsFile + ".cache";
            var sourceKey = SourceKey(requestLines, texts);
            var cached = ReadDiscovery(cacheFile, sourceKey, texts);

            // 有效快照已确认这些源码含活动 Npm 标识。首次构建仍由 Roslyn 识别条件编译和转义名称。
            if (cached is null && !sources.Any(tree => tree.GetRoot(cancellationToken).DescendantTokens()
                    .Any(token => token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == "Npm")))
            {
                File.Delete(output);
                if (noImports is not null)
                    await File.WriteAllTextAsync(noImports, string.Empty, cancellationToken);
                return 0;
            }

            var manifest = NpmWorkspace.FindProjectManifest(project, File.Exists);
            var compilation = new Lazy<CSharpCompilation>(() => CSharpCompilation.Create(Path.GetFileNameWithoutExtension(project), sources,
                inputs["reference"].Select(ParseReference), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
            if (manifest is null)
            {
                var sourceRequests = NpmSourceRequests.Discover(compilation.Value, packages: null, cancellationToken);
                var selection = NpmWorkspace.Select(project, sourceRequests, File.Exists);
                if (selection.Conflicts.Count != 0)
                {
                    foreach (var (candidate, site) in selection.Conflicts)
                        Report(site, $"npm usage resolves to '{candidate}', but this C# project uses multiple npm workspaces.");
                    return 1;
                }
                manifest = selection.Manifest;
            }
            if (manifest is null)
            {
                // A nested manifest can appear without any source edits. Do not
                // publish the no-imports sentinel once source might use npm.
                File.Delete(output);
                return 0;
            }

            var packages = NpmValueMetadataProvider.ListPackageNames(Path.GetDirectoryName(manifest)!);
            var (requests, bindings) = await DiscoverBuildRequestsAsync(cacheFile, sourceKey, cached, compilation, inputs["reference"],
                packages, Tree, cancellationToken);
            if (requests.Count == 0)
            {
                File.Delete(output);
                return 0;
            }

            var projectionFile = inputsFile + ".projection.cache";
            var store = inputs["store"].SingleOrDefault();
            var validation = new NpmValueMetadataProvider.Validation();
            var observed = new Dictionary<(string Specifier, string? Realpaths), NpmValueMetadataProvider.ModuleResolution>();
            var fingerprints = new Dictionary<string, string?>(StringComparer.Ordinal);
            var selections = new Dictionary<string, string>(StringComparer.Ordinal);
            string? typescript = null;
            var reusable = bindings is not null;
            var provider = new NpmValueMetadataProvider(store)
            {
                ObserveModuleValidation = (tool, module) =>
                {
                    reusable &= module is not null && (typescript is null || typescript == tool);
                    typescript = tool;
                    if (module is not { } snapshot)
                        return;
                    var key = (snapshot.Module.Specifier, JsonSerializer.Serialize(snapshot.Module.Realpaths));
                    if (!observed.TryAdd(key, snapshot.Module))
                        reusable &= observed[key].ModulePath == snapshot.Module.ModulePath;
                    foreach (var (path, hash) in snapshot.Inputs)
                        if (!fingerprints.TryAdd(path, hash))
                            reusable &= fingerprints[path] == hash;
                }
            };
            var outputHash = NpmValueMetadataProvider.Fingerprint(output);
            if (bindings is not null && await ReadProjectionAsync(projectionFile, cancellationToken) is { } previous &&
                previous.Version == NpmProjectionCache.Version && previous.Sources == sourceKey &&
                previous.Bindings == bindings && previous.Manifest == manifest && previous.Store == provider.ResolveStore() &&
                outputHash == previous.Output &&
                await TryValidateProjectionAsync(previous, provider, packages, validation, cancellationToken))
                return 0;
            validation.Clear();

            var failed = false;
            var source = await ResolveAsync(manifest, packages, requests, store, Report, cancellationToken,
                provider: provider, validation: validation, selections: selections);
            if (failed)
                return 1;
            var sourceBytes = Encoding.UTF8.GetBytes(source);
            var sourceHash = Convert.ToHexString(SHA256.HashData(sourceBytes));
            if (outputHash != sourceHash)
            {
                // CoreCompile reads this TFM/configuration's active file. Publish
                // the complete source before making its validation snapshot visible.
                var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporary, sourceBytes, cancellationToken);
                    File.Move(temporary, output, overwrite: true);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            if (reusable && typescript is not null)
            {
                var result = new BuildProjection(NpmProjectionCache.Version, sourceKey, bindings!, manifest,
                    provider.ResolveStore(), typescript, selections, observed.Values.ToArray(), fingerprints, sourceHash);
                await NpmValueMetadataProvider.WriteCachedSnapshotAsync(projectionFile, result, cancellationToken);
            }
            return 0;

            void Report(NpmSourceRequest request, string message)
            {
                var span = request.Location.GetMappedLineSpan();
                diagnostics.WriteLine($"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1}): error JAZOR: {message}");
                failed = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            diagnostics.WriteLine($"error JAZOR: {ex.Message}");
            return 1;
        }
    }

    private sealed record RequestSite(string Namespace, string? Member, bool Unqualified, int Tree, int Start, int Length);
    private sealed record Discovery(string Sources, string Bindings, RequestSite[] Sites);
    private sealed record BuildProjection(string Version, string Sources, string Bindings, string Manifest, string Store,
        string TypeScript, Dictionary<string, string> Selections, NpmValueMetadataProvider.ModuleResolution[] Modules,
        Dictionary<string, string?> Inputs, string Output);

    private static async Task<BuildProjection?> ReadProjectionAsync(string file, CancellationToken token)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<BuildProjection>(stream, NpmValueMetadataProvider.JsonOptions, token)
                is { Modules.Length: > 0, Selections.Count: > 0, Inputs.Count: > 0 } snapshot && snapshot.Modules.All(module =>
                    module is { Specifier.Length: > 0, ModulePath.Length: > 0 }) ? snapshot : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (JsonException) { return null; }
    }

    private static async Task<bool> TryValidateProjectionAsync(BuildProjection previous, NpmValueMetadataProvider provider,
        IReadOnlyList<string> packages, NpmValueMetadataProvider.Validation validation, CancellationToken token)
    {
        try
        {
            foreach (var (ns, module) in previous.Selections)
            {
                var matches = await FindModulesAsync(previous.Manifest, ns, packages, provider, validation, token);
                if (matches.Count != 1 || matches[0] != module)
                    return false;
            }
            return await provider.ValidateBuildModulesAsync(Path.GetDirectoryName(previous.Manifest)!, previous.TypeScript,
                previous.Modules, previous.Inputs, validation, token);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Resolution failures are reported at their C# sites by the normal projection path.
            return false;
        }
    }

    private static string SourceKey(string[] inputs, SourceText[] texts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            inputs,
            Generator = typeof(NpmSourceRequests).Module.ModuleVersionId,
            Roslyn = typeof(CSharpCompilation).Module.ModuleVersionId
        }));
        foreach (var text in texts)
            hash.AppendData(text.GetChecksum().AsSpan());
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static Discovery? ReadDiscovery(string file, string key, SourceText[] texts)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (JsonSerializer.Deserialize<Discovery>(stream, NpmValueMetadataProvider.JsonOptions) is { Sites: { } sites } hit &&
                hit.Sources == key && sites.All(site => site is not null && (uint)site.Tree < (uint)texts.Length &&
                    site.Start >= 0 && site.Length >= 0 && site.Start <= texts[site.Tree].Length - site.Length &&
                    !string.IsNullOrEmpty(site.Namespace)))
                return hit;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        return null;
    }

    private static async Task<(IReadOnlyList<NpmSourceRequest> Requests, string? Bindings)> DiscoverBuildRequestsAsync(string file, string sourceKey,
        Discovery? cached, Lazy<CSharpCompilation> compilation, IEnumerable<string> references, IReadOnlyList<string> packages,
        Func<int, SyntaxTree> tree, CancellationToken token)
    {
        if (cached is { Bindings: { } previousBindings })
        {
            var versions = compilation.IsValueCreated ? BoundVersions(compilation.Value) : FileVersions(references);
            if (BindingsKey(packages, versions, token) == previousBindings)
                return (cached.Sites.Select(site => new NpmSourceRequest(site.Namespace, site.Member,
                    Location.Create(tree(site.Tree), new TextSpan(site.Start, site.Length)), site.Unqualified)).ToArray(), previousBindings);
        }

        var bound = compilation.Value;
        var requests = NpmSourceRequests.Discover(bound, packages, token);
        // 发布时从实际参与 Roslyn 绑定的元数据取 MVID。探测缓存后发生的 DLL 替换也不会写入错误的键。
        var key = BindingsKey(packages, BoundVersions(bound), token);
        if (key is not null)
        {
            var indices = bound.SyntaxTrees.Select((item, index) => (item, index)).ToDictionary(pair => pair.item, pair => pair.index);
            var snapshot = new Discovery(sourceKey, key, requests.Select(request => new RequestSite(request.NpmNamespace,
                request.MemberName, request.IsUnqualified, indices[request.Location.SourceTree!],
                request.Location.SourceSpan.Start, request.Location.SourceSpan.Length)).ToArray());
            await NpmValueMetadataProvider.WriteCachedSnapshotAsync(file, snapshot, token);
        }
        return (requests, key);
    }

    private static string? BindingsKey(IReadOnlyList<string> packages, IEnumerable<Guid> versions, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(packages));
        try
        {
            foreach (var version in versions)
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(version.ToByteArray());
            }
        }
        catch (Exception error) when (error is BadImageFormatException or IOException)
        {
            // 不可用的引用交回正常的 Roslyn 绑定路径。
            return null;
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static IEnumerable<Guid> BoundVersions(CSharpCompilation compilation) =>
        compilation.References.Cast<PortableExecutableReference>().SelectMany(reference =>
            ((AssemblyMetadata)reference.GetMetadata()).GetModules().Select(module => module.GetModuleVersionId()));

    private static IEnumerable<Guid> FileVersions(IEnumerable<string> references)
    {
        foreach (var reference in references)
        {
            var path = reference[(reference.IndexOf('|') + 1)..];
            // 只映射 CLI 元数据，同 Roslyn 编译一样计入多模块程序集的所有 MVID。
            using var assembly = AssemblyMetadata.CreateFromFile(path);
            foreach (var module in assembly.GetModules())
                yield return module.GetModuleVersionId();
        }
    }

    internal static async Task<string> ResolveAsync(string project, IReadOnlyList<string> packages,
        IReadOnlyList<NpmSourceRequest> requests, string? store, Action<NpmSourceRequest, string> report,
        CancellationToken cancellationToken, bool includeEditorLinks = false, NpmValueMetadataProvider? provider = null,
        NpmValueMetadataProvider.Validation? validation = null, Dictionary<string, string>? selections = null)
    {
        var directory = Path.GetDirectoryName(project)!;
        provider ??= new NpmValueMetadataProvider(store);
        // 一次投影里的导出列表和签名共享同一声明图，下次构建仍重新验证文件内容。
        validation ??= new NpmValueMetadataProvider.Validation();
        var exports = new List<NpmValueExport>();
        var groups = requests.GroupBy(request => request.NpmNamespace, StringComparer.Ordinal).ToArray();
        foreach (var group in groups)
        {
            var site = group.First();
            try
            {
                var matches = await FindModulesAsync(project, group.Key, packages, provider, validation, cancellationToken);
                if (matches.Count != 1)
                {
                    report(site, matches.Count == 0
                        ? $"No public npm export matches {group.Key} in {directory}."
                        : $"{group.Key} matches multiple npm specifiers: {string.Join(", ", matches)}.");
                    continue;
                }
                var module = matches[0];
                selections?.Add(group.Key, module);
                var members = group.Where(request => request.MemberName is not null).ToArray();
                if (members.Length == 0)
                    continue;
                var index = (await provider.ListValueExportsAsync(project, module, validation, cancellationToken))
                    .ToLookup(NpmNames.ValueNameFor, StringComparer.Ordinal);
                // Some projected overloads acquire managed suffixes. Ask for a prefix only
                // as a candidate; its declaration must actually supply that overload.
                var selected = new List<(string Export, string? Suffix, NpmSourceRequest Site)>();
                foreach (var member in members)
                {
                    var name = member.MemberName!;
                    var matchesByName = NpmExportSelection.FindMembers(index, name);
                    if (matchesByName.Count > 1 && matchesByName[0].Suffix is null)
                        report(member, $"{name} matches multiple exports of {module}: {string.Join(", ", matchesByName.Select(match => match.Export))}.");
                    else
                        selected.AddRange(matchesByName.Select(match => (match.Export, match.Suffix, member)));
                }
                var byExport = selected.ToLookup(candidate => candidate.Export, StringComparer.Ordinal);
                var projections = await provider.ReadValueProjectionsAsync(project, module,
                    byExport.Select(items => items.Key).ToArray(), validation, cancellationToken);
                foreach (var value in projections.Values)
                    if (byExport[value.ExportName].Any(item => NpmExportSelection.Matches(value, item.Suffix)))
                        exports.Add(value);
                foreach (var (name, error) in projections.Errors)
                    foreach (var item in byExport[name].Where(item => item.Suffix is null))
                        report(item.Site, $"{module} ({name}): {error}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                report(site, $"{group.Key}: {ex.Message}");
            }
        }
        var namespaces = groups.Select(group => group.Key).ToArray();
        return includeEditorLinks
            ? NpmBindings.GenerateEditorSource(directory, namespaces, exports, cancellationToken)
            : NpmBindings.GenerateCachedSource(namespaces, exports, cancellationToken);
    }

    private static Task<IReadOnlyList<string>> FindModulesAsync(string project, string ns, IReadOnlyList<string> packages,
        NpmValueMetadataProvider provider, NpmValueMetadataProvider.Validation validation, CancellationToken token) =>
        NpmExportSelection.FindModulesAsync(ns, packages,
            package => provider.ListSpecifiersAsync(project, package, ns, validation, token), validatePackageRoot: true);

    private static PortableExecutableReference ParseReference(string input)
    {
        var parts = input.Split('|', 2);
        var aliases = parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToImmutableArray();
        return MetadataReference.CreateFromFile(parts[1], new MetadataReferenceProperties(aliases: aliases));
    }
}
