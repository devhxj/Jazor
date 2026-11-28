using System.Text.Json;
using Jazor.Common;

namespace Jazor.Emit;

/// <summary>
/// Resolves binding metadata and materializes the selected local package resources.
/// External npm/JSR packages stay as bare package imports; only an explicit embedded-mjs
/// manifest contributes local files. The resolver consumes explicit manifest edges and never
/// scans a third-party package directory to infer a dependency.
/// </summary>
internal sealed class LibraryMaterializer
{
    private const int ManifestSchemaVersion = 2;
    internal const string ModuleType = "module";
    internal const string SourceMapType = "source-map";
    private const string StyleType = "style";
    private const string LicenseType = "license";
    private const string StaticType = "static";
    private const string WorkerType = "worker";

    public LibraryAssets Materialize(
        IEnumerable<string> manifestPaths,
        string destinationRoot,
        BuildMode mode,
        IEnumerable<string>? requiredImports = null,
        IEnumerable<string>? providedModulePaths = null,
        IEnumerable<ProjectedNpmPackage>? projectedPackages = null,
        IReadOnlySet<string>? bundlerPackages = null)
    {
        ArgumentNullException.ThrowIfNull(manifestPaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationRoot);

        var destination = Path.GetFullPath(destinationRoot);
        // Read manifest metadata first. File bytes and provider constraints are validated only
        // after roots have selected a dependency closure; an unrelated transitive package must
        // not make an otherwise valid build fail because it is not part of this output.
        var manifests = manifestPaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .Select(LibraryManifest.LoadMetadata)
            .ToArray();

        var importIndex = CreateImportIndex(manifests);
        var unresolvedExternalPackages = new Dictionary<string, LibraryPackageReference>(StringComparer.Ordinal);
        var projectedDependencies = (projectedPackages ?? []).ToLookup(package => package.Specifier,
            package => package.Dependency, StringComparer.Ordinal);
        var selectedImports = SelectImports(
            importIndex,
            mode,
            requiredImports,
            providedModulePaths,
            unresolvedExternalPackages,
            projectedDependencies,
            bundlerPackages);
        var selectedManifests = ResolveManifestClosure(selectedImports, manifests);
        var providersById = selectedManifests.ToDictionary(static manifest => manifest.LibraryId, StringComparer.Ordinal);
        selectedManifests = OrderByDependencies(selectedManifests, providersById);
        // A selected manifest is an integrity boundary: validate every declaration in that
        // package (including profile variants and associated maps) before touching the output.
        // Manifests outside this closure remain metadata-only and cannot block the build.
        foreach (var manifest in selectedManifests)
            manifest.ValidateAllFiles();

        var plan = new MaterializationPlan(destination);

        foreach (var manifest in selectedManifests)
        {
            var selected = selectedImports
                .Where(selection => ReferenceEquals(selection.Manifest, manifest))
                .OrderBy(static selection => selection.Specifier, StringComparer.Ordinal)
                .ToArray();

            // External npm/JSR manifests are package metadata. Their module bytes and package
            // styles are supplied by the package manager; a binding must never copy a historical
            // dist snapshot. Explicit non-module resources such as license/static/worker files
            // remain producer-owned and are copied through the same integrity-checked carrier.
            foreach (var file in manifest.Files.Where(file =>
                         manifest.IsEmbedded || file.Type is LicenseType or StaticType or WorkerType))
            {
                plan.Add(manifest, file, owner: "root");
            }

            if (manifest.IsEmbedded)
            {
                foreach (var style in manifest.Styles)
                {
                    plan.Add(manifest, style, owner: "style");
                    plan.AddStyle(manifest, style.Path);
                }
            }

            foreach (var selection in selected)
                AddEntryClosure(plan, selection, mode);
        }

        // The selected set is already closed over package dependencies. This check catches a
        // malformed index even when a provider was duplicated with identical bytes.
        var missing = selectedImports
            .Select(static selection => selection.Specifier)
            .Where(specifier => !plan.ImportPaths.ContainsKey(specifier))
            .OrderBy(static specifier => specifier, StringComparer.Ordinal)
            .ToArray();
        if (missing.Length > 0)
        {
            throw new LibraryException(
                "JAZOR_LIBRARY_IMPORT_MISSING",
                $"No library manifest provides: {string.Join(", ", missing)}.");
        }

        var packageReferences = plan.ImportPaths.Keys
            .OrderBy(static specifier => specifier, StringComparer.Ordinal)
            .ToDictionary(
                static specifier => specifier,
                specifier => ResolvePackageReference(importIndex[specifier][0].Manifest, specifier, manifests),
                StringComparer.Ordinal);
        foreach (var reference in unresolvedExternalPackages.Values)
        {
            if (packageReferences.TryGetValue(reference.Name, out var existing) && !Equals(existing, reference))
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_PACKAGE_CONFLICT",
                    $"Package '{reference.Name}' resolves to conflicting external identities.");
            }

            packageReferences[reference.Name] = reference;
        }
        foreach (var specifier in selectedImports.Select(selection => selection.Specifier))
        {
            if (projectedDependencies.Contains(specifier))
                RequireCompatibleProjectedVersion(specifier, packageReferences[specifier], projectedDependencies);
        }
        plan.Commit();
        return new LibraryAssets(
            new Dictionary<string, string>(plan.ImportPaths, StringComparer.Ordinal),
            new Dictionary<string, string>(plan.BrowserImportPaths, StringComparer.Ordinal),
            plan.StylePaths.ToArray(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            plan.PublishAssets.ToArray(),
            plan.MaterializedPaths.ToArray(),
            selectedManifests.Select(static manifest => manifest.SourcePath).ToArray(),
            packageReferences)
        {
            ClrModules = plan.GetClrModules(),
        };

    }

    private static void RequireCompatibleProjectedVersion(string specifier, LibraryPackageReference reference,
        ILookup<string, string> projectedDependencies)
    {
        var dependencies = projectedDependencies[specifier].Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (dependencies.Length != 0 && (reference.Source != "npm" || dependencies.Any(dependency => dependency != reference.Version)))
            throw new LibraryException("JAZOR_LIBRARY_PACKAGE_CONFLICT",
                $"Projected import '{specifier}' requires npm dependency {string.Join(", ", dependencies)}, " +
                $"but its manifest supplies {reference.Source} version '{reference.Version}'.");
    }

    private static LibraryPackageReference ResolvePackageReference(
        LibraryManifest manifest,
        string specifier,
        IReadOnlyList<LibraryManifest> manifests)
    {
        var packageName = LibraryPackageIdentity.GetPackageName(specifier);
        // 只合并显式 import 的子路径身份，不推断任何新 import。Authored package
        // metadata remains authoritative; embedded carriers keep their local source identity.
        if (manifest.IsEmbedded || manifest.Packages.ContainsKey(packageName) ||
            string.Equals(specifier, packageName, StringComparison.Ordinal))
        {
            return manifest.GetPackageReference(specifier);
        }

        var candidates = manifests
            .Where(provider => !ReferenceEquals(provider, manifest))
            .Select(provider => (
                Manifest: provider,
                Reference: provider.Packages.TryGetValue(packageName, out var reference)
                    ? reference
                    : !provider.IsEmbedded && provider.Imports.ContainsKey(packageName)
                        ? provider.GetPackageReference(packageName)
                        : null))
            .Where(static candidate => candidate.Reference?.Source is "npm" or "jsr")
            .ToArray();
        var identities = candidates
            .Select(static candidate => candidate.Reference!)
            // SRI digests contain case-sensitive Base64. Ordinal tuple equality preserves
            // distinct package bytes even when their encoded digests differ only by case.
            .DistinctBy(static reference => (reference.Name, reference.Version, reference.Source, reference.Integrity))
            .ToArray();
        if (identities.Length > 1)
        {
            throw new LibraryException(
                "JAZOR_LIBRARY_PACKAGE_CONFLICT",
                $"Declared subpath import '{specifier}' cannot reuse package '{packageName}' because " +
                "the supplied manifests provide conflicting identities: " +
                string.Join("; ", candidates.Select(static candidate =>
                    $"'{candidate.Manifest.SourcePath}' ({candidate.Reference!.Source}, " +
                    $"version '{candidate.Reference.Version}', integrity '{candidate.Reference.Integrity ?? "<none>"}')")) +
                ". Declare the intended package identity explicitly or supply one consistent identity.");
        }

        // A standalone manifest may already own a package through its manifest version.
        // Reuse changes that default only when another supplied manifest pins one identity.
        return identities.Length == 1 ? identities[0] : manifest.GetPackageReference(specifier);
    }

    private static void ValidateUniqueLibraries(IReadOnlyList<LibraryManifest> manifests)
    {
        foreach (var group in manifests.GroupBy(static manifest => manifest.LibraryId, StringComparer.Ordinal))
        {
            var versions = group.Select(static manifest => manifest.Version)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static version => version, StringComparer.Ordinal)
                .ToArray();
            if (versions.Length > 1)
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_VERSION_CONFLICT",
                    $"Library '{group.Key}' has conflicting versions: {string.Join(", ", versions)}.");
            }

            if (group.Skip(1).Any())
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_PROVIDER_DUPLICATE",
                    $"Library '{group.Key}' is provided by more than one manifest.");
            }
        }
    }

    private static LibraryManifest[] ResolveManifestClosure(
        IReadOnlyList<ImportSelection> selectedImports,
        IReadOnlyList<LibraryManifest> manifests)
    {
        var candidatesById = manifests
            .GroupBy(static manifest => manifest.LibraryId, StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => group
                    .OrderBy(static manifest => manifest.Version, StringComparer.Ordinal)
                    .ThenBy(static manifest => manifest.SourcePath, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                StringComparer.Ordinal);
        var selectedByPath = new Dictionary<string, LibraryManifest>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<LibraryManifest>();

        foreach (var selection in selectedImports)
        {
            if (selectedByPath.TryAdd(selection.Manifest.SourcePath, selection.Manifest))
                queue.Enqueue(selection.Manifest);
        }

        while (queue.Count > 0)
        {
            var manifest = queue.Dequeue();
            foreach (var requirement in manifest.Requires.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                if (!candidatesById.TryGetValue(requirement.Key, out var candidates) || candidates.Length == 0)
                {
                    if (manifest.Source is "npm" or "jsr")
                        continue;

                    throw new LibraryException(
                        "JAZOR_LIBRARY_PROVIDER_MISSING",
                        $"Library '{manifest.LibraryId}' requires provider '{requirement.Key}', but no matching manifest was supplied.");
                }

                var versions = candidates
                    .Select(static candidate => candidate.Version)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static version => version, StringComparer.Ordinal)
                    .ToArray();
                if (versions.Length > 1)
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_VERSION_CONFLICT",
                        $"Library '{requirement.Key}' has conflicting versions: {string.Join(", ", versions)}.");
                }

                if (candidates.Length > 1)
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_PROVIDER_DUPLICATE",
                        $"Library '{requirement.Key}' is provided by more than one manifest.");
                }

                var provider = candidates[0];
                if (!Satisfies(provider.Version, requirement.Value))
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_VERSION_MISMATCH",
                        $"Library '{manifest.LibraryId}' requires '{requirement.Key}' version '{requirement.Value}', but '{provider.Version}' was supplied.");
                }

                if (selectedByPath.TryAdd(provider.SourcePath, provider))
                    queue.Enqueue(provider);
            }
        }

        var selected = selectedByPath.Values.ToArray();
        ValidateUniqueLibraries(selected);
        return selected;
    }

    private static Dictionary<string, IReadOnlyList<ImportSelection>> CreateImportIndex(
        IReadOnlyList<LibraryManifest> manifests)
    {
        var imports = new Dictionary<string, List<ImportSelection>>(StringComparer.Ordinal);
        foreach (var manifest in manifests)
        {
            foreach (var pair in manifest.Imports.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                var specifier = ValidatePackageSpecifier(pair.Key, "import");
                var selection = new ImportSelection(manifest, specifier, pair.Value);
                if (!imports.TryGetValue(specifier, out var candidates))
                {
                    candidates = [];
                    imports.Add(specifier, candidates);
                }

                candidates.Add(selection);
            }
        }

        return imports.ToDictionary(
            static pair => pair.Key,
            static pair => (IReadOnlyList<ImportSelection>)pair.Value
                .OrderBy(selection => selection.Manifest.LibraryId, StringComparer.Ordinal)
                .ThenBy(selection => selection.Manifest.Version, StringComparer.Ordinal)
                .ThenBy(selection => selection.Manifest.SourcePath, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            StringComparer.Ordinal);
    }

    private static bool EquivalentEntry(ImportSelection left, ImportSelection right)
    {
        // Different bindings may declare the same external peer (for example
        // Floating UI and Vue Query both own vue-demi dependency edges). Compare
        // that package's identity, not the unrelated binding library versions.
        var external = left.Manifest.Source is "npm" or "jsr" && right.Manifest.Source is "npm" or "jsr";
        if (external
            ? left.Manifest.GetPackageReference(left.Entry.Path) != right.Manifest.GetPackageReference(right.Entry.Path)
            : !string.Equals(left.Manifest.LibraryId, right.Manifest.LibraryId, StringComparison.Ordinal) ||
              !string.Equals(left.Manifest.Version, right.Manifest.Version, StringComparison.Ordinal))
        {
            return false;
        }

        var a = left.Entry;
        var b = right.Entry;
        return string.Equals(a.Type, b.Type, StringComparison.Ordinal) &&
               string.Equals(a.Path, b.Path, StringComparison.Ordinal) &&
               string.Equals(a.Hash, b.Hash, StringComparison.OrdinalIgnoreCase) &&
               a.Dependencies.SequenceEqual(b.Dependencies, StringComparer.Ordinal) &&
               a.ModuleDependencies.SequenceEqual(b.ModuleDependencies, StringComparer.Ordinal) &&
               a.Styles.SequenceEqual(b.Styles) &&
               a.Files.SequenceEqual(b.Files);
    }

    private static IReadOnlyList<ImportSelection> SelectImports(
        IReadOnlyDictionary<string, IReadOnlyList<ImportSelection>> importsBySpecifier,
        BuildMode mode,
        IEnumerable<string>? requiredImports,
        IEnumerable<string>? providedModulePaths,
        IDictionary<string, LibraryPackageReference> unresolvedExternalPackages,
        ILookup<string, string> projectedDependencies,
        IReadOnlySet<string>? bundlerPackages)
    {
        // 应用模块自己提供的路径可能也出现在 PackageImports 中。按路径建一次索引。
        var provided = requiredImports is null ? null :
            providedModulePaths?.Select(NormalizeComparisonPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var requested = requiredImports is null
            ? importsBySpecifier.Keys
            : requiredImports
                .Where(static value => !string.IsNullOrWhiteSpace(value))
                .Select(static value => value.Trim())
                .Where(value => provided is null || !provided.Contains(NormalizeComparisonPath(value)));

        var selected = new Dictionary<string, ImportSelection>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        ImportSelection Resolve(string specifier)
        {
            if (!importsBySpecifier.TryGetValue(specifier, out var candidates) || candidates.Count == 0)
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_IMPORT_MISSING",
                    $"No library manifest provides: {specifier}.");
            }

            var first = candidates[0];
            var distinctProviders = candidates
                .Select(static candidate => candidate.Manifest.SourcePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            if (distinctProviders > 1 &&
                candidates.All(candidate =>
                    string.Equals(candidate.Manifest.LibraryId, first.Manifest.LibraryId, StringComparison.Ordinal) &&
                    string.Equals(candidate.Manifest.Version, first.Manifest.Version, StringComparison.Ordinal)))
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_PROVIDER_DUPLICATE",
                    $"Library '{first.Manifest.LibraryId}' is provided by more than one manifest.");
            }

            if (candidates.Skip(1).Any(candidate => !EquivalentEntry(first, candidate)))
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_IMPORT_CONFLICT",
                    $"Library import '{specifier}' is provided by incompatible package assets. " +
                    "Keep exactly one version/provider in the restore graph.");
            }

            return first;
        }

        void Add(string specifier, bool packageEdge, ImportSelection? ownerSelection = null)
        {
            specifier = ValidatePackageSpecifier(specifier, "dependency");
            if (selected.ContainsKey(specifier))
                return;
            if (!importsBySpecifier.TryGetValue(specifier, out var candidates) || candidates.Count == 0)
            {
                // An npm/JSR dependency can be intentionally left to NodeApi's package
                // resolver. The owning manifest must still provide its package identity so the
                // generated project remains exact and auditable.
                var reference = ownerSelection?.Manifest.GetPackageReference(specifier);
                if (reference is not null && reference.Source is "npm" or "jsr")
                {
                    RequireCompatibleProjectedVersion(specifier, reference, projectedDependencies);
                    AddExternal(reference);
                    return;
                }

                var dependencies = projectedDependencies[specifier].Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                if (dependencies.Length > 1)
                    throw new LibraryException("JAZOR_LIBRARY_PACKAGE_CONFLICT",
                        $"Projected import '{specifier}' requires conflicting npm dependencies: {string.Join(", ", dependencies)}.");
                if (dependencies.Length == 1)
                {
                    AddExternal(new LibraryPackageReference(LibraryPackageIdentity.GetPackageName(specifier), dependencies[0], "npm"));
                    return;
                }

                // The consuming bundler resolves declared package subpaths. Explicit
                // providers above still own embedded assets and package metadata.
                if (bundlerPackages?.Contains(LibraryPackageIdentity.GetPackageName(specifier)) == true)
                    return;

                throw new LibraryException(
                    "JAZOR_LIBRARY_IMPORT_MISSING",
                    $"No library manifest provides: {specifier}.");
            }

            var selection = Resolve(specifier);
            if (!visiting.Add(specifier))
            {
                // A module dependency can describe an ordinary ESM cycle. Package dependency
                // cycles are a manifest/provider error and remain rejected deterministically.
                if (packageEdge)
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_IMPORT_CYCLE",
                        $"Library import dependency cycle contains '{specifier}'.");
                }

                return;
            }

            foreach (var dependency in selection.Entry.Dependencies)
                Add(dependency, packageEdge: true, ownerSelection: selection);
            visiting.Remove(specifier);
            selected.Add(specifier, selection);
        }

        void AddExternal(LibraryPackageReference reference)
        {
            if (unresolvedExternalPackages.TryGetValue(reference.Name, out var existing) && !Equals(existing, reference))
                throw new LibraryException("JAZOR_LIBRARY_PACKAGE_CONFLICT",
                    $"Package '{reference.Name}' resolves to conflicting external identities '{existing.Version}' and '{reference.Version}'.");
            unresolvedExternalPackages[reference.Name] = reference;
        }

        foreach (var specifier in requested
                     .Where(static value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.Ordinal)
                     .OrderBy(static value => value, StringComparer.Ordinal))
        {
            Add(specifier, packageEdge: true);
        }

        return selected.Values
            .OrderBy(static selection => selection.Manifest.LibraryId, StringComparer.Ordinal)
            .ThenBy(static selection => selection.Manifest.Version, StringComparer.Ordinal)
            .ThenBy(static selection => selection.Specifier, StringComparer.Ordinal)
            .ToArray();
    }

    private static void AddEntryClosure(
        MaterializationPlan plan,
        ImportSelection selection,
        BuildMode mode)
    {
        var identity = selection.Manifest.LibraryId + "\n" + selection.Manifest.Version + "\n" + selection.Specifier;
        // ESM graphs are allowed to contain cycles. Mark an entry before following its edges so a
        // back-edge is treated as an already selected module; package `requires` cycles are still
        // rejected separately by SelectImports because those are version/provider cycles.
        if (!plan.SelectedEntries.Add(identity))
            return;

        try
        {
            var entry = selection.Entry;
            var selectedPath = entry.Path;
            if (!selection.Manifest.IsEmbedded)
            {
                // Keep the authored bare specifier intact. Standard JavaScript tooling resolves it through the
                // restored package.json/exports graph; no local projection or import-map alias is
                // created for an external package.
                // Keep the C# logical import as the graph key, while allowing metadata to map it
                // to the exact upstream package export. This preserves authored binding paths and
                // gives NodeApi/Vite the real package entry (`pkg/es/button/index.mjs`, etc.).
                plan.AddImport(
                    selection.Specifier,
                    selectedPath,
                    selectedPath,
                    hash: null);
                return;
            }

            var selectedHash = selection.Entry.Hash;
            if (string.IsNullOrWhiteSpace(selectedHash))
                throw new LibraryException(
                    "JAZOR_LIBRARY_ENTRY_HASH_MISSING",
                    $"Embedded library '{selection.Manifest.LibraryId}' entry '{selection.Specifier}' must declare a SHA-256 hash.");
            var mainFile = new ManifestFile(ModuleType, selectedPath, selectedHash, selection.Specifier);
            plan.Add(selection.Manifest, mainFile, owner: selection.Specifier);
            var targetRelativePath = plan.GetTargetRelativePath(selection.Manifest, selectedPath);
            plan.AddImport(
                selection.Specifier,
                targetRelativePath,
                targetRelativePath,
                selectedHash,
                selection.Manifest,
                selectedPath);

            foreach (var style in entry.Styles)
            {
                plan.Add(selection.Manifest, style, owner: selection.Specifier);
                plan.AddStyle(selection.Manifest, style.Path);
            }

            foreach (var file in entry.Files)
                plan.Add(selection.Manifest, file, owner: selection.Specifier);

            var moduleDependencies = entry.ModuleDependencies;
            foreach (var dependency in moduleDependencies)
            {
                // A module edge is always owned by the manifest that declares it. Cross-library
                // edges use the package-dependency channel above; consulting the global import
                // index here would let an unrelated provider silently capture a local identity.
                // An imported module may itself declare module edges. Resolve it through the
                // owning manifest's import table and recurse so the complete ESM closure is
                // materialized (for example IndexModule -> RuntimeModule -> StringModule).
                if (selection.Manifest.Imports.TryGetValue(dependency, out var dependencyEntry))
                {
                    AddEntryClosure(
                        plan,
                        new ImportSelection(selection.Manifest, dependency, dependencyEntry),
                        mode);
                    continue;
                }

                var file = selection.Manifest.FindModule(dependency, mode)
                    ?? throw new LibraryException(
                        "JAZOR_LIBRARY_MODULE_DEPENDENCY_MISSING",
                        $"Library '{selection.Manifest.LibraryId}' entry '{selection.Specifier}' declares missing module dependency '{dependency}'.");
                plan.Add(selection.Manifest, file, owner: selection.Specifier);
            }
        }
        catch
        {
            // Materialize constructs a new plan per request; remove the mark so the in-memory
            // state cannot make a subsequent caller observe a failed partial traversal.
            plan.SelectedEntries.Remove(identity);
            throw;
        }
    }

    private static LibraryManifest[] OrderByDependencies(
        IReadOnlyList<LibraryManifest> manifests,
        IReadOnlyDictionary<string, LibraryManifest> providers)
    {
        var ordered = new List<LibraryManifest>(manifests.Count);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(LibraryManifest manifest)
        {
            if (visited.Contains(manifest.LibraryId))
                return;
            if (!visiting.Add(manifest.LibraryId))
            {
                throw new LibraryException(
                    "JAZOR_LIBRARY_DEPENDENCY_CYCLE",
                    $"Library dependency cycle contains '{manifest.LibraryId}'.");
            }

            foreach (var dependency in manifest.Requires.Keys.OrderBy(static id => id, StringComparer.Ordinal))
            {
                if (providers.TryGetValue(dependency, out var provider))
                    Visit(provider);
            }

            visiting.Remove(manifest.LibraryId);
            visited.Add(manifest.LibraryId);
            ordered.Add(manifest);
        }

        foreach (var manifest in manifests.OrderBy(static item => item.LibraryId, StringComparer.Ordinal))
            Visit(manifest);
        return ordered.ToArray();
    }

    private static string NormalizeComparisonPath(string path)
        => path.Replace('\\', '/').Trim().TrimStart('.', '/');

    private static string ValidatePackageSpecifier(string value, string kind)
        => ECMAScriptModulePath.ValidateExternalImportSpecifier(value);


    private static bool Satisfies(string versionText, string rangeText)
    {
        if (!TryParsePackageVersion(versionText, out var version))
            throw new LibraryException("JAZOR_LIBRARY_VERSION_INVALID", $"Library version '{versionText}' is invalid.");

        var range = rangeText.Trim();
        if (range.Length == 0)
            throw new LibraryException("JAZOR_LIBRARY_VERSION_INVALID", $"Library version range '{rangeText}' is invalid.");

        var alternatives = range.Split("||", StringSplitOptions.TrimEntries);
        foreach (var alternative in alternatives)
        {
            if (!TrySatisfiesRangeClause(version, alternative, out var satisfies))
                throw new LibraryException("JAZOR_LIBRARY_VERSION_INVALID", $"Library version range '{rangeText}' is invalid.");

            if (satisfies)
                return true;
        }

        return false;
    }

    private static bool TrySatisfiesRangeClause(
        PackageVersion version,
        string clause,
        out bool satisfies)
    {
        satisfies = false;
        var tokens = clause.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            return false;

        foreach (var token in tokens)
        {
            if (!TryEvaluateRangeToken(version, token, out var tokenSatisfies))
                return false;
            if (!tokenSatisfies)
                return true;
        }

        satisfies = true;
        return true;
    }

    private static bool TryEvaluateRangeToken(
        PackageVersion version,
        string token,
        out bool satisfies)
    {
        satisfies = false;
        if (token is "*" or "x" or "X")
        {
            satisfies = true;
            return true;
        }

        if (token.StartsWith('^') || token.StartsWith('~'))
        {
            if (!TryParsePackageVersion(token[1..], out var minimum))
                return false;

            var maximum = token[0] == '^'
                ? GetCaretUpperBound(minimum)
                : GetTildeUpperBound(minimum);
            satisfies = version.CompareTo(minimum) >= 0 && version.CompareTo(maximum) < 0;
            return true;
        }

        var operation = "=";
        var value = token;
        foreach (var candidate in new[] { ">=", "<=", ">", "<", "=" })
        {
            if (!token.StartsWith(candidate, StringComparison.Ordinal))
                continue;
            operation = candidate;
            value = token[candidate.Length..];
            break;
        }

        if (!TryParseRangeVersion(value, out var parsed, out var componentCount))
            return false;

        // A partial bare version is the npm-compatible major/minor range. Comparators use the
        // missing components as zero, which is the useful interpretation for peer constraints.
        if (operation == "=" && componentCount < 3)
        {
            var upper = componentCount == 1
                ? new PackageVersion(parsed.Major + 1, 0, 0, null)
                : new PackageVersion(parsed.Major, parsed.Minor + 1, 0, null);
            satisfies = version.CompareTo(parsed) >= 0 && version.CompareTo(upper) < 0;
            return true;
        }

        var comparison = version.CompareTo(parsed);
        satisfies = operation switch
        {
            ">=" => comparison >= 0,
            ">" => comparison > 0,
            "<=" => comparison <= 0,
            "<" => comparison < 0,
            _ => comparison == 0
        };
        return true;
    }

    private static bool TryParseRangeVersion(
        string value,
        out PackageVersion version,
        out int componentCount)
    {
        componentCount = 0;
        version = default;
        var text = value.Trim();
        if (text.Length == 0)
            return false;

        var parts = text.Split('.', StringSplitOptions.None);
        if (parts.Length is < 1 or > 3)
            return false;

        if (!parts.Any(static part => part is "*" or "x" or "X"))
        {
            if (!TryParsePackageVersion(text, out version))
                return false;
            componentCount = parts[0].Split('-', '+')[0].Length == 0
                ? 0
                : parts.Length;
            return true;
        }

        foreach (var part in parts)
        {
            if (part is "*" or "x" or "X")
                break;
            if (part.Length == 0 || !part.All(char.IsDigit))
                return false;
            componentCount++;
        }

        if (componentCount == 0)
        {
            version = new PackageVersion(0, 0, 0, null);
            return true;
        }

        var numeric = parts.Take(componentCount).Select(int.Parse).ToArray();
        version = new PackageVersion(
            numeric[0],
            numeric.Length > 1 ? numeric[1] : 0,
            numeric.Length > 2 ? numeric[2] : 0,
            null);
        return true;
    }

    private static PackageVersion GetCaretUpperBound(PackageVersion minimum)
        => minimum.Major > 0
            ? new PackageVersion(minimum.Major + 1, 0, 0, null)
            : minimum.Minor > 0
                ? new PackageVersion(0, minimum.Minor + 1, 0, null)
                : new PackageVersion(0, 0, minimum.Patch + 1, null);

    private static PackageVersion GetTildeUpperBound(PackageVersion minimum)
        => new(minimum.Major, minimum.Minor + 1, 0, null);

    private static bool TryParsePackageVersion(string value, out PackageVersion version)
    {
        version = default;
        var text = value.Trim();
        if (text.Length == 0)
            return false;

        var metadataIndex = text.IndexOf('+', StringComparison.Ordinal);
        var metadata = metadataIndex >= 0 ? text[(metadataIndex + 1)..] : null;
        if (metadataIndex >= 0)
            text = text[..metadataIndex];

        var separatorIndex = text.IndexOf('-', StringComparison.Ordinal);
        var numeric = separatorIndex >= 0 ? text[..separatorIndex] : text;
        var prerelease = separatorIndex >= 0 ? text[(separatorIndex + 1)..] : null;
        if (prerelease is not null &&
            (prerelease.Length == 0 || !prerelease.All(static character =>
                char.IsLetterOrDigit(character) || character is '.' or '-')))
            return false;
        if (metadata is not null &&
            (metadata.Length == 0 || !metadata.All(static character =>
                char.IsLetterOrDigit(character) || character is '.' or '-')))
            return false;

        var parts = numeric.Split('.');
        if (parts.Length is < 1 or > 3 || parts.Any(static part =>
                part.Length == 0 || part.Any(static character => !char.IsDigit(character)) || !int.TryParse(part, out _)))
            return false;

        var numbers = parts.Select(static part => int.Parse(part)).ToArray();
        version = new PackageVersion(
            numbers[0],
            numbers.Length > 1 ? numbers[1] : 0,
            numbers.Length > 2 ? numbers[2] : 0,
            prerelease);
        return true;
    }

    private readonly record struct PackageVersion(int Major, int Minor, int Patch, string? Prerelease)
        : IComparable<PackageVersion>
    {
        public int CompareTo(PackageVersion other)
        {
            var result = Major.CompareTo(other.Major);
            if (result != 0)
                return result;
            result = Minor.CompareTo(other.Minor);
            if (result != 0)
                return result;
            result = Patch.CompareTo(other.Patch);
            if (result != 0)
                return result;
            if (Prerelease is null)
                return other.Prerelease is null ? 0 : 1;
            if (other.Prerelease is null)
                return -1;
            return StringComparer.Ordinal.Compare(Prerelease, other.Prerelease);
        }
    }

    private static string GetSafePath(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new InvalidOperationException($"Library asset path must be relative: '{relativePath}'.");

        var normalizedRoot = EnsureDirectorySeparator(Path.GetFullPath(root));
        var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Library asset path escapes its package: '{relativePath}'.");
        return candidate;
    }

    private static string EnsureDirectorySeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static string NormalizePath(string path)
    {
        var normalized = path.Replace('\\', '/').Trim();
        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.StartsWith("/", StringComparison.Ordinal) ||
            Path.IsPathRooted(normalized))
        {
            throw new InvalidOperationException($"Manifest path must be relative: '{path}'.");
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static segment => segment != ".")
            .ToArray();
        if (segments.Length == 0 || segments.Any(static segment => segment == ".."))
            throw new InvalidOperationException($"Manifest path cannot escape its package: '{path}'.");
        return string.Join('/', segments);
    }

    private static string NormalizeHash(string hash)
        => ArtifactHash.RequireSha256(hash, "Manifest SHA-256 hash");

    private sealed class MaterializationPlan(string destinationRoot)
    {
        private readonly Dictionary<string, PlannedFile> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string?> _importHashes = new(StringComparer.Ordinal);
        private readonly List<string> _stylePaths = [];
        private readonly List<LibraryPublishAsset> _publishAssets = [];

        public string DestinationRoot { get; } = destinationRoot;

        public Dictionary<string, string> ImportPaths { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> BrowserImportPaths { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Owners for embedded manifest imports reached through the selected module closure.
        /// Package projection generation uses this set instead of only the package roots so
        /// cross-namespace imports such as System/* receive exact local exports.
        /// </summary>
        public Dictionary<string, MaterializedModuleOwner> ModuleOwners { get; } = new(StringComparer.Ordinal);

        public IReadOnlyList<string> StylePaths => _stylePaths;

        public IReadOnlyList<LibraryPublishAsset> PublishAssets => _publishAssets;

        /// <summary>
        /// The exact output closure selected by the manifest traversal. Consumers that reuse a
        /// materialization must copy this list rather than scanning a package workspace, which
        /// would re-introduce unrelated entry points and assets into the bundle graph.
        /// </summary>
        public IReadOnlyList<string> MaterializedPaths
            => _files.Keys
                .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

        public HashSet<string> SelectedEntries { get; } = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, MaterializedClrModule> GetClrModules()
        {
            var modules = new SortedDictionary<string, MaterializedClrModule>(StringComparer.Ordinal);
            foreach (var (specifier, owner) in ModuleOwners)
            {
                var path = owner.PackageRelativePath;
                if (owner.Manifest.IsCoreSource && path.StartsWith("clr/", StringComparison.Ordinal) &&
                    path.EndsWith(".js", StringComparison.Ordinal))
                {
                    var dependencies = owner.Manifest.Imports[specifier].ModuleDependencies
                        .Select(dependency => owner.Manifest.FindModule(dependency, BuildMode.Development)!.Path)
                        .ToArray();
                    modules.Add(path, new MaterializedClrModule(_files[path].Hash, dependencies));
                }
            }
            return modules;
        }

        public void Add(LibraryManifest manifest, ManifestFile file, string owner)
        {
            var sourceRelativePath = NormalizePath(file.Path);
            var sourcePath = GetSafePath(manifest.Directory, sourceRelativePath);
            var expectedHash = NormalizeHash(file.Hash);
            var targetRelativePath = sourceRelativePath;
            if (_files.TryGetValue(targetRelativePath, out var existing))
            {
                if (!string.Equals(existing.Hash, expectedHash, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(existing.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase))
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_ASSET_CONFLICT",
                        $"Different package assets claim output path '{targetRelativePath}'.");
                }
                return;
            }

            // ValidateAllFiles 已校验 embedded 清单里的每个声明；复制后仍校验实际临时文件。
            if (!manifest.IsEmbedded)
                manifest.ValidateFile(sourcePath, expectedHash, sourceRelativePath);

            _files.Add(targetRelativePath, new PlannedFile(sourcePath, targetRelativePath, expectedHash, owner));
            if (file.Type is StaticType or WorkerType or LicenseType)
                _publishAssets.Add(new LibraryPublishAsset(file.Type, targetRelativePath));
        }

        public string GetTargetRelativePath(LibraryManifest manifest, string packageRelativePath)
        {
            // ECMAScript 自有源码 carrier 的声明路径就是项目源码路径，逐字写入；
            // 不再为任何 carrier 合成 packages/ 投影根。
            // 载体内部的 import 已由编译器写成相对 specifier（D3），因此无需包投影来解析。
            if (manifest.IsEmbedded)
                return NormalizePath(packageRelativePath);

            // External package files are producer-owned assets. Keep their declared relative
            // path; package identity is represented only in package.json and bare imports.
            return NormalizePath(packageRelativePath);
        }

        public void AddImport(
            string specifier,
            string targetRelativePath,
            string browserTarget,
            string? hash,
            LibraryManifest? ownerManifest = null,
            string? ownerPackageRelativePath = null)
        {
            if (_importHashes.TryGetValue(specifier, out var existingHash))
            {
                if (!string.Equals(existingHash, hash, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(ImportPaths[specifier], targetRelativePath, StringComparison.Ordinal) ||
                    !string.Equals(BrowserImportPaths[specifier], browserTarget, StringComparison.Ordinal))
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_IMPORT_CONFLICT",
                        $"Logical import '{specifier}' resolves to incompatible assets.");
                }

                if (ownerManifest is not null && ownerPackageRelativePath is not null)
                {
                    if (ModuleOwners.TryGetValue(specifier, out var existingOwner) &&
                        (!ReferenceEquals(existingOwner.Manifest, ownerManifest) ||
                         !string.Equals(existingOwner.PackageRelativePath, ownerPackageRelativePath, StringComparison.Ordinal)))
                    {
                        throw new LibraryException(
                            "JAZOR_LIBRARY_IMPORT_CONFLICT",
                            $"Logical import '{specifier}' resolves to incompatible package owners.");
                    }

                    ModuleOwners[specifier] = new MaterializedModuleOwner(ownerManifest, ownerPackageRelativePath);
                }
                return;
            }

            _importHashes.Add(specifier, hash);
            ImportPaths.Add(specifier, targetRelativePath);
            BrowserImportPaths.Add(specifier, browserTarget);
            if (ownerManifest is not null && ownerPackageRelativePath is not null)
                ModuleOwners.Add(specifier, new MaterializedModuleOwner(ownerManifest, ownerPackageRelativePath));
        }

        public void AddStyle(LibraryManifest manifest, string packageRelativePath)
        {
            var target = GetTargetRelativePath(manifest, packageRelativePath);
            if (!_stylePaths.Contains(target, StringComparer.Ordinal))
                _stylePaths.Add(target);
        }

        /// <summary>
        /// 就地写入 carrier 文件。
        ///
        /// ECMAScript 自有源码按声明路径写入项目源码树（clr/**、runtime/**、dist/**），
        /// 单文件先复制到同目录临时文件、校验 hash、再 rename，避免半写文件；
        /// 不做 staging、备份或回滚。顺带清理已退役的载体目录。
        /// </summary>
        public void Commit()
        {
            // DestinationRoot 是项目根，必须存在：external npm/JSR 绑定不物化任何文件，
            // 但调用方仍会在该根上写 package.json、pnpm-lock.yaml 等（见 EmitPipeline）。
            Directory.CreateDirectory(DestinationRoot);

            // 退役载体：packages/ 曾是 binding-owned 包根，vendor/ecmascript/embedded 是更早的布局。
            // 自有源码现在直接写在项目源码树里，残留目录必须移除，否则会被 NodeApi/Vite
            // 当作包图的一部分。
            foreach (var retired in new[] { "packages", "vendor", "ecmascript", "embedded" })
                DeleteDirectory(Path.Combine(DestinationRoot, retired));

            foreach (var file in _files.Values.OrderBy(static item => item.TargetRelativePath, StringComparer.OrdinalIgnoreCase))
            {
                var target = GetSafePath(DestinationRoot, file.TargetRelativePath);
                // Keep unchanged carrier files stable: replacing them triggers unrelated Vite
                // updates and can fail on Windows while a dev-server read handle is open.
                // 按内容 hash 判断；依赖更新或输出损坏时仍走原来的校验与原子写入。
                if (File.Exists(target) &&
                    string.Equals(EmitContentHash.ComputeFile(target), file.Hash, StringComparison.OrdinalIgnoreCase))
                    continue;

                var directory = Path.GetDirectoryName(target);
                if (!string.IsNullOrWhiteSpace(directory))
                    Directory.CreateDirectory(directory);

                var temporary = target + ".jazor-tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.Copy(file.SourcePath, temporary, overwrite: true);
                    if (!string.Equals(EmitContentHash.ComputeFile(temporary), file.Hash, StringComparison.OrdinalIgnoreCase))
                        throw new LibraryException(
                            "JAZOR_LIBRARY_FILE_HASH_MISMATCH",
                            $"Materialized file '{file.TargetRelativePath}' failed hash verification.");

                    File.Move(temporary, target, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
            }
        }

        private static void DeleteDirectory(string path)
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }


        private sealed record PlannedFile(string SourcePath, string TargetRelativePath, string Hash, string Owner);
    }

    private sealed record ImportSelection(LibraryManifest Manifest, string Specifier, ImportEntry Entry);
}

/// <summary>Resolved local imports, styles, and source manifests for one build.</summary>
internal sealed record LibraryAssets(
    IReadOnlyDictionary<string, string> ImportPaths,
    IReadOnlyDictionary<string, string> BrowserImportPaths,
    IReadOnlyList<string> StylePaths,
    IReadOnlyList<string> ExternalStyleModuleImports,
    IReadOnlyList<string> ExternalStylesheetPaths,
    IReadOnlyList<LibraryPublishAsset> PublishAssets,
    IReadOnlyList<string> MaterializedPaths,
    IReadOnlyList<string> ManifestPaths,
    IReadOnlyDictionary<string, LibraryPackageReference> PackageReferences)
{
    public IReadOnlyDictionary<string, MaterializedClrModule> ClrModules { get; init; } = new Dictionary<string, MaterializedClrModule>();
}

internal sealed record MaterializedClrModule(string Hash, string[] Dependencies);

/// <summary>
/// The package identity that owns a selected import. This is kept alongside the materialized
/// path so package-project generation never has to infer a version from a materialized path.
/// </summary>
internal sealed record LibraryPackageReference(
    string Name,
    string Version,
    string Source,
    string? Integrity = null,
    string? AuthoredName = null)
{
    /// <summary>Canonical package directory used by NodeApi's npm compatibility resolver.</summary>
    public string CanonicalName => LibraryPackageIdentity.GetCanonicalName(this);
}

/// <summary>Manifest owner and source path for one embedded module import.</summary>
internal sealed record MaterializedModuleOwner(
    LibraryManifest Manifest,
    string PackageRelativePath);

/// <summary>A selected non-bundled library asset that must retain its package-relative URL.</summary>
internal sealed record LibraryPublishAsset(
    string Type,
    string RelativePath);

/// <summary>One typed resource entry in a JS resource manifest.</summary>
internal sealed record ManifestFile(
    string Type,
    string Path,
    string Hash,
    string? ModuleId = null);

/// <summary>One package-resolved entry point for a logical module import.</summary>
internal sealed record ImportEntry(
    string Type,
    string Path,
    string? Hash,
    IReadOnlyList<string> Dependencies,
    IReadOnlyList<string> ModuleDependencies,
    IReadOnlyList<ManifestFile> Styles,
    IReadOnlyList<ManifestFile> Files)
{
}

/// <summary>Validated package manifest for one browser-ready binding library.</summary>
internal sealed record LibraryManifest(
    string SourcePath,
    string LibraryId,
    string Version,
    IReadOnlyDictionary<string, ImportEntry> Imports,
    IReadOnlyDictionary<string, string> Requires,
    IReadOnlyList<ManifestFile> Styles,
    IReadOnlyList<ManifestFile> Files,
    IReadOnlyDictionary<string, LibraryPackageReference> Packages,
    string Source)
{
    public string Directory => Path.GetDirectoryName(SourcePath)!;

    public static LibraryManifest Load(string manifestPath)
        => LoadCore(manifestPath, validateFiles: true);

    internal static LibraryManifest LoadMetadata(string manifestPath)
        => LoadCore(manifestPath, validateFiles: false);

    private static LibraryManifest LoadCore(string manifestPath, bool validateFiles)
    {
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("Library manifest was not found.", manifestPath);

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = document.RootElement;
            var schemaVersion = GetRequiredInt(root, "schemaVersion");
            if (schemaVersion != 2)
                throw new InvalidOperationException($"Unsupported library manifest schema version '{schemaVersion}' in '{manifestPath}'.");

            var libraryId = GetRequiredString(root, "libraryId");
            var version = GetRequiredString(root, "version");
            if (libraryId.Contains('/') || libraryId.Contains('\\') || libraryId.Contains(':'))
                throw new InvalidOperationException($"Library id '{libraryId}' is not a stable package id.");

            var source = ReadSource(root, manifestPath);
            var imports = ReadImports(root, manifestPath, source);
            var requires = ReadRequires(root);
            var styles = ReadTypedFiles(root, "styles", "style");
            var files = ReadTypedFiles(root, "files", "license", "static", "worker");
            var packages = ReadPackages(root, version);
            if (imports.Count == 0)
                throw new InvalidOperationException($"Library manifest '{manifestPath}' does not declare an import.");

            var manifest = new LibraryManifest(
                Path.GetFullPath(manifestPath),
                libraryId,
                version,
                imports,
                requires,
                styles,
                files,
                packages,
                source);
            if (validateFiles)
                manifest.ValidateAllFiles();
            return manifest;
        }
        catch (LibraryException)
        {
            throw;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Library manifest '{manifestPath}' is not valid JSON: {ex.Message}", ex);
        }
    }

    public LibraryPackageReference GetPackageReference(string specifier)
    {
        var packageName = GetPackageName(specifier);
        if (Packages.TryGetValue(packageName, out var package))
            return package;

        if (IsCoreSource)
            return new LibraryPackageReference(specifier, Version, "embedded-mjs");

        // A package without an explicit package table uses its import's package name as the
        // identity. The source still comes from the manifest; there is no legacy dist fallback.
        return new LibraryPackageReference(packageName, Version, Source);
    }

    public bool IsCoreSource
        => string.Equals(LibraryId, "ecmascript", StringComparison.Ordinal) && IsEmbedded;

    public bool IsEmbedded
        => string.Equals(Source, "embedded-mjs", StringComparison.Ordinal);

    public string GetPackageNameForPath(string path)
    {
        // An embedded package may use a scoped npm-compatible identity (for example
        // @jazor/vue-runtime) that is intentionally different from the binding library id.
        // Every materialized file must use the same identity as its package projection;
        // infer it only from an explicit embedded package declaration.
        var embeddedPackages = Packages.Values
            .Where(static package => string.Equals(package.Source, "embedded-mjs", StringComparison.Ordinal))
            .Select(static package => package.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (embeddedPackages.Length == 1)
            return embeddedPackages[0];

        var importPackages = Imports.Keys
            .Select(GetPackageName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (importPackages.Length == 1)
            return importPackages[0];

        return LibraryId;
    }

    public ManifestFile? FindModule(string moduleId, BuildMode mode)
    {
        if (Imports.TryGetValue(moduleId, out var entry))
        {
            if (!IsEmbedded)
                return null;

            return new ManifestFile(LibraryMaterializer.ModuleType, entry.Path, entry.Hash!, moduleId);
        }

        return AllFiles().FirstOrDefault(file =>
            string.Equals(file.Type, LibraryMaterializer.ModuleType, StringComparison.Ordinal) &&
            string.Equals(file.ModuleId, moduleId, StringComparison.Ordinal));
    }

    private IEnumerable<ManifestFile> AllFiles()
    {
        var entryFiles = Imports.SelectMany(pair =>
        {
            var entry = pair.Value;
            return new[]
            {
                new ManifestFile(LibraryMaterializer.ModuleType, entry.Path, entry.Hash!, pair.Key)
            }.Concat(entry.Styles)
             .Concat(entry.Files);
        });

        return Files.Concat(Styles).Concat(entryFiles)
            .GroupBy(static file => file.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                if (group.Any(file => file != first))
                {
                    throw new InvalidOperationException(
                        $"Library '{LibraryId}' declares conflicting metadata for '{first.Path}'.");
                }

                return first;
            });
    }

    internal void ValidateAllFiles()
    {
        // External npm/JSR bindings describe upstream package identities and entry specifiers;
        // their package files are supplied by NodeApi. Only an explicit embedded-mjs package
        // validates local files.
        if (!IsEmbedded)
            return;

        var files = AllFiles().ToArray();
        foreach (var file in files)
        {
            var normalizedPath = NormalizeManifestPath(file.Path);
            var sourcePath = GetSafePath(Directory, normalizedPath);
            ValidateFile(sourcePath, NormalizeManifestHash(file.Hash), normalizedPath);
        }

        ValidateModuleReferences(files);
    }

    internal void ValidateFile(string sourcePath, string expectedHash, string relativePath)
    {
        if (!File.Exists(sourcePath))
            throw new LibraryException("JAZOR_LIBRARY_FILE_MISSING", $"Library '{LibraryId}' file '{relativePath}' was not found.");
        if (!string.Equals(EmitContentHash.ComputeFile(sourcePath), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new LibraryException("JAZOR_LIBRARY_FILE_HASH_MISMATCH", $"Library '{LibraryId}' file '{relativePath}' hash does not match its manifest.");
    }

    private void ValidateModuleReferences(IReadOnlyList<ManifestFile> files)
    {
        var moduleFiles = new Dictionary<string, List<ManifestFile>>(StringComparer.Ordinal);
        foreach (var entry in Imports)
        {
            AddModuleVariant(moduleFiles, entry.Key, new ManifestFile(
                LibraryMaterializer.ModuleType,
                entry.Value.Path,
                entry.Value.Hash!,
                entry.Key));
        }

        foreach (var file in files.Where(file =>
                     string.Equals(file.Type, LibraryMaterializer.ModuleType, StringComparison.Ordinal)))
        {
            var moduleId = file.ModuleId!;
            if (moduleFiles.TryGetValue(moduleId, out var existing))
            {
                if (existing.Any(candidate => SameModuleFile(candidate, file)))
                {
                    continue;
                }

                throw new InvalidOperationException(
                    $"Library '{LibraryId}' declares conflicting module id '{moduleId}'.");
            }

            moduleFiles.Add(moduleId, [file]);
        }

        foreach (var sourceMap in files.Where(file =>
                     string.Equals(file.Type, LibraryMaterializer.SourceMapType, StringComparison.Ordinal)))
        {
            if (!moduleFiles.ContainsKey(sourceMap.ModuleId!))
            {
                throw new InvalidOperationException(
                    $"Library '{LibraryId}' source map '{sourceMap.Path}' references missing module id '{sourceMap.ModuleId}'.");
            }
        }

        foreach (var entry in Imports)
        {
            var dependencies = entry.Value.ModuleDependencies
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static value => value, StringComparer.Ordinal);
            foreach (var dependency in dependencies)
            {
                if (!moduleFiles.ContainsKey(dependency))
                {
                    throw new LibraryException(
                        "JAZOR_LIBRARY_MODULE_DEPENDENCY_MISSING",
                        $"Library '{LibraryId}' entry '{entry.Key}' declares missing module dependency '{dependency}'.");
                }
            }
        }
    }

    private static void AddModuleVariant(
        IDictionary<string, List<ManifestFile>> moduleFiles,
        string moduleId,
        ManifestFile file)
    {
        if (!moduleFiles.TryGetValue(moduleId, out var variants))
        {
            moduleFiles.Add(moduleId, [file]);
            return;
        }

        if (!variants.Any(candidate => SameModuleFile(candidate, file)))
            variants.Add(file);
    }

    private static bool SameModuleFile(ManifestFile left, ManifestFile right)
        => string.Equals(left.Type, right.Type, StringComparison.Ordinal) &&
           string.Equals(left.Path, right.Path, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(left.Hash, right.Hash, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(left.ModuleId, right.ModuleId, StringComparison.Ordinal);

    private static Dictionary<string, ImportEntry> ReadImports(
        JsonElement root,
        string manifestPath,
        string? source)
    {
        if (!root.TryGetProperty("imports", out var importsElement) || importsElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Library manifest '{manifestPath}' must contain an imports object.");

        var imports = new Dictionary<string, ImportEntry>(StringComparer.Ordinal);
        foreach (var property in importsElement.EnumerateObject())
        {
            var specifier = property.Name.Trim();
            if (string.IsNullOrWhiteSpace(specifier))
                throw new LibraryException("JAZOR_LIBRARY_IMPORT_INVALID", $"Library import '{property.Name}' must be a logical package specifier.");
            if (property.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Library import '{specifier}' must define a typed module entry.");

            var type = GetRequiredString(property.Value, "type");
            if (!string.Equals(type, "module", StringComparison.Ordinal))
                throw new InvalidOperationException($"Library import '{specifier}' has unsupported type '{type}'.");
            var path = ReadEntryPath(property.Value, "path", specifier, source);
            var hash = ReadEntryHash(property.Value, "hash", source);
            var entry = new ImportEntry(
                type,
                path,
                hash,
                ReadPackageDependencies(property.Value, "dependencies"),
                ReadModuleDependencies(property.Value, "moduleDependencies"),
                ReadTypedFiles(property.Value, "styles", "style"),
                ReadTypedFiles(property.Value, "files", "module", "source-map", "static", "worker", "license"));
            imports.Add(specifier, entry);
        }
        return imports;
    }

    private static string ReadEntryPath(
        JsonElement element,
        string name,
        string fallbackSpecifier,
        string? source)
    {
        if (!TryGetProperty(element, out var property, name) || property.ValueKind == JsonValueKind.Null)
        {
            if (source is "npm" or "jsr")
                return fallbackSpecifier;
            throw new InvalidOperationException($"Library import entry must contain '{name}'.");
        }

        if (property.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.GetString()))
            throw new InvalidOperationException($"Library import entry field '{name}' must be a non-empty string.");

        var value = property.GetString()!.Trim();
        return source is "npm" or "jsr"
            ? ECMAScriptModulePath.ValidateExternalImportSpecifier(value)
            : NormalizeManifestPath(value);
    }

    private static string ReadSource(JsonElement root, string manifestPath)
    {
        if (!TryGetProperty(root, out var property, "source", "packageSource", "Source") ||
            property.ValueKind == JsonValueKind.Null)
        {
            throw new InvalidOperationException(
                $"Library manifest '{manifestPath}' must declare source 'npm', 'jsr', or 'embedded-mjs'.");
        }

        if (property.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException($"Library manifest '{manifestPath}' source must be a string.");

        var source = property.GetString()?.Trim();
        if (source is not ("npm" or "jsr" or "embedded-mjs"))
        {
            throw new InvalidOperationException(
                $"Library manifest '{manifestPath}' has unsupported source '{source}'.");
        }

        return source;
    }

    private static string? ReadEntryHash(JsonElement element, string name, string? source)
    {
        if (!TryGetProperty(element, out var property, name) || property.ValueKind == JsonValueKind.Null)
        {
            if (string.Equals(source, "embedded-mjs", StringComparison.Ordinal))
                throw new InvalidOperationException($"Library import entry must contain '{name}'.");
            return null;
        }

        if (property.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException($"Library import entry field '{name}' must be a string.");

        var value = property.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            if (string.Equals(source, "embedded-mjs", StringComparison.Ordinal))
                throw new InvalidOperationException($"Library import entry field '{name}' cannot be empty.");
            return null;
        }

        return NormalizeManifestHash(value);
    }

    private static Dictionary<string, string> ReadRequires(JsonElement root)
    {
        var requires = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("requires", out var element) || element.ValueKind == JsonValueKind.Null)
            return requires;
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Library manifest property 'requires' must be an object.");
        foreach (var property in element.EnumerateObject())
            requires.Add(property.Name, GetJsonString(property.Value, "requires"));
        return requires;
    }

    private static Dictionary<string, LibraryPackageReference> ReadPackages(JsonElement root, string defaultVersion)
    {
        var packages = new Dictionary<string, LibraryPackageReference>(StringComparer.Ordinal);
        if (!root.TryGetProperty("packages", out var element) || element.ValueKind == JsonValueKind.Null)
            return packages;
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Library manifest property 'packages' must be an object.");

        foreach (var property in element.EnumerateObject())
        {
            var name = GetPackageName(property.Name);
            if (!string.Equals(name, property.Name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Library package metadata key '{property.Name}' must be a package name, not a subpath.");
            }
            if (property.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Library package '{name}' must be an object.");

            var source = GetRequiredString(property.Value, "source");
            if (source is not ("npm" or "jsr" or "embedded-mjs"))
            {
                throw new InvalidOperationException(
                    $"Library package '{name}' has unsupported source '{source}'.");
            }

            var version = TryGetString(property.Value, "version") ?? defaultVersion;
            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException($"Library package '{name}' must declare a version.");
            var integrity = TryGetString(property.Value, "integrity");
            if (!string.IsNullOrWhiteSpace(integrity) && !integrity.StartsWith("sha", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Library package '{name}' integrity must use a standard sha digest.");
            }

            var authoredName = LibraryPackageIdentity.ResolveAuthoredName(
                name,
                source,
                version,
                TryGetString(property.Value, "specifier") ?? TryGetString(property.Value, "authoredName"));
            if (!string.Equals(GetPackageName(authoredName), authoredName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Library package '{name}' authored specifier '{authoredName}' must be a package name.");
            }

            packages.Add(
                authoredName,
                new LibraryPackageReference(
                    authoredName,
                    version,
                    source,
                    integrity,
                    AuthoredName: authoredName));
        }

        return packages;
    }

    private static string GetPackageName(string specifier)
    {
        var normalized = ECMAScriptModulePath.ValidateExternalImportSpecifier(specifier);
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var count = normalized.StartsWith('@') ? 2 : 1;
        if (segments.Length < count || segments.Take(count).Any(static segment => string.IsNullOrWhiteSpace(segment)))
            throw new LibraryException("JAZOR_LIBRARY_IMPORT_INVALID", $"Library package '{specifier}' is invalid.");
        return string.Join('/', segments.Take(count));
    }

    private static IReadOnlyList<string> ReadPackageDependencies(JsonElement element, string name)
    {
        var values = ReadStringArray(element, name);
        return values
            .Select(ECMAScriptModulePath.ValidateExternalImportSpecifier)
            .ToArray();
    }

    private static IReadOnlyList<string> ReadModuleDependencies(JsonElement element, string name)
    {
        var values = ReadStringArray(element, name);
        // This field is explicitly the module-edge channel. Values are package-relative paths;
        // a value may also equal another logical import key and will be resolved through the
        // manifest import index before the local-file fallback. Do not classify these strings via
        // Names such as `System/Foo.js` and `dist/chunk.mjs` are valid local module identities.
        // This explicit module-edge channel therefore needs no package/path classification.
        return values.Select(NormalizeManifestPath)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<ManifestFile> ReadTypedFiles(
        JsonElement element,
        string name,
        params string[] allowedTypes)
    {
        if (!element.TryGetProperty(name, out var filesElement) || filesElement.ValueKind == JsonValueKind.Null)
            return [];
        if (filesElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException($"Library manifest property '{name}' must be an array of typed files.");

        var files = new List<ManifestFile>();
        foreach (var item in filesElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Library manifest '{name}' entries must be objects.");
            var type = GetRequiredString(item, "type");
            if (!allowedTypes.Contains(type, StringComparer.Ordinal))
                throw new InvalidOperationException($"Library manifest '{name}' entry type '{type}' is not allowed.");
            var path = NormalizeManifestPath(GetRequiredString(item, "path"));
            var hash = NormalizeManifestHash(GetRequiredString(item, "hash"));
            var moduleId = TryGetString(item, "moduleId");
            if (string.Equals(type, LibraryMaterializer.ModuleType, StringComparison.Ordinal) ||
                string.Equals(type, LibraryMaterializer.SourceMapType, StringComparison.Ordinal))
            {
                moduleId = NormalizeModuleId(moduleId, type, path);
            }
            else if (!string.IsNullOrWhiteSpace(moduleId))
            {
                throw new InvalidOperationException(
                    $"Library manifest '{name}' entry '{path}' type '{type}' cannot declare moduleId.");
            }
            files.Add(new ManifestFile(type, path, hash, moduleId));
        }

        return files
            .GroupBy(static file => file.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                if (group.Any(file => file != first))
                    throw new InvalidOperationException($"Library manifest '{name}' declares conflicting file '{first.Path}'.");
                return first;
            })
            .OrderBy(static file => file.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var valuesElement) || valuesElement.ValueKind == JsonValueKind.Null)
            return [];
        if (valuesElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException($"Library manifest property '{name}' must be an array.");

        return valuesElement.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : throw new InvalidOperationException($"Library manifest '{name}' must contain strings."))
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Select(static value => value!.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
    }

    private static string GetRequiredString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidOperationException($"Library manifest is missing required string '{name}'.");
        return value.GetString()!;
    }

    private static string? TryGetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool TryGetProperty(
        JsonElement element,
        out JsonElement value,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out value))
                return true;
        }

        value = default;
        return false;
    }

    private static string GetJsonString(JsonElement value, string field)
        => value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidOperationException($"Library manifest field '{field}' must be a non-empty string.");

    private static int GetRequiredInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result)
            ? result
            : throw new InvalidOperationException($"Library manifest is missing required integer '{name}'.");

    private static string NormalizeManifestPath(string value)
    {
        var normalized = value.Replace('\\', '/').Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(normalized))
            throw new InvalidOperationException($"Library manifest path must be relative: '{value}'.");
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static segment => segment != ".")
            .ToArray();
        if (segments.Length == 0 || segments.Any(static segment => segment == ".."))
            throw new InvalidOperationException($"Library manifest path cannot escape package root: '{value}'.");
        return string.Join('/', segments);
    }

    private static string NormalizeManifestHash(string value)
        => ArtifactHash.RequireSha256(value, "Library manifest SHA-256 hash");

    private static string NormalizeModuleId(string? value, string type, string path)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Library manifest {type} entry '{path}' must declare moduleId.");
        }

        var normalized = value.Trim().Replace('\\', '/');
        if (normalized.StartsWith("/", StringComparison.Ordinal) ||
            Path.IsPathRooted(normalized) ||
            normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(static segment => segment == ".."))
        {
            throw new InvalidOperationException(
                $"Library manifest module id '{value}' must be a logical relative identity.");
        }

        return normalized;
    }

    private static string GetSafePath(string root, string relativePath)
    {
        var normalizedRoot = Path.GetFullPath(root);
        var rootWithSeparator = normalizedRoot.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedRoot
            : normalizedRoot + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Library manifest path escapes package root: '{relativePath}'.");
        return candidate;
    }
}

/// <summary>Stable library-manifest failure surfaced by debug and release lanes.</summary>
internal sealed class LibraryException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}
