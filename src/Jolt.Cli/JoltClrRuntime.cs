using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class JoltClrRuntime
{
    private static readonly System.Reflection.Assembly Assembly = typeof(JoltClrRuntime).Assembly;
    private static readonly Lazy<JsonElement> PackagedImports = new(() =>
    {
        using var stream = Assembly.GetManifestResourceStream("Jolt.Clr.manifest.json")!;
        using var catalog = JsonDocument.Parse(stream);
        return catalog.RootElement.GetProperty("imports").Clone();
    });

    internal sealed record EmitModule(string? Hash, string[]? Dependencies);

    public static IReadOnlyDictionary<string, string> ReadModules(IEnumerable<string> roots)
    {
        var modules = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, entry) in DependencyClosure(roots))
            modules.Add(path, ReadModule(path, entry.GetProperty("path").GetString()!));
        return modules;
    }

    internal static IReadOnlyDictionary<string, EmitModule> ReadEmitModules(JsonElement manifest)
    {
        var entries = new Dictionary<string, EmitModule>(StringComparer.Ordinal);
        if (manifest.TryGetProperty("clrModules", out var modules))
        {
            var hasHashes = manifest.TryGetProperty("clrModuleHashes", out var declared);
            var hasDependencies = manifest.TryGetProperty("clrModuleDependencies", out var dependencies);
            foreach (var module in modules.EnumerateArray())
            {
                var path = module.GetString()!;
                entries.Add(path, new EmitModule(hasHashes ? declared.GetProperty(path).GetString() : null,
                    hasDependencies ? dependencies.GetProperty(path).EnumerateArray().Select(edge => edge.GetString()!).ToArray() : null));
            }
        }
        return entries;
    }

    internal static bool ValidateSharedModules(string output, IEnumerable<string> roots,
        IReadOnlyDictionary<string, EmitModule> provided, CancellationToken token)
    {
        if (provided.Count == 0)
            return true;
        foreach (var (path, packaged) in DependencyClosure(roots, provided))
        {
            token.ThrowIfCancellationRequested();
            if (provided.TryGetValue(path, out var emitted) && (!TryGetExpectedHash(emitted, packaged, out var hash) ||
                !MatchesFile(JoltOutput.Resolve(output, path), hash)))
                return false;
        }
        return true;
    }

    internal static (Dictionary<string, string> Owned, Dictionary<string, string> Repairs) PlanOutput(
        string output, IEnumerable<string> roots, IReadOnlyDictionary<string, EmitModule> provided, CancellationToken token)
    {
        var owned = new Dictionary<string, string>(StringComparer.Ordinal);
        var repairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, packaged) in DependencyClosure(roots, provided))
        {
            token.ThrowIfCancellationRequested();
            if (!provided.TryGetValue(path, out var emitted))
            {
                owned.Add(path, ReadModule(path, packaged.GetProperty("path").GetString()!));
                continue;
            }

            var file = JoltOutput.Resolve(output, path);
            if (!TryGetExpectedHash(emitted, packaged, out var expectedHash))
                throw new IOException($"The shared CLR runtime module '{file}' has no verifiable hash. Rebuild the .NET host to update its CLR inventory.");
            if (MatchesFile(file, expectedHash))
                continue;

            // Only replace Emit-owned bytes when its persisted hash authorizes this exact repair.
            if (packaged.ValueKind != JsonValueKind.Undefined &&
                string.Equals(emitted.Hash, packaged.GetProperty("hash").GetString(), StringComparison.OrdinalIgnoreCase))
            {
                var content = ReadModule(path, packaged.GetProperty("path").GetString()!);
                if (string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))),
                    emitted.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    repairs.Add(path, content);
                    continue;
                }
            }

            throw new IOException($"The shared CLR runtime module '{file}' is missing or has changed. Rebuild the .NET host to restore the version recorded by Emit.");
        }
        return (owned, repairs);
    }

    private static bool TryGetExpectedHash(EmitModule emitted, JsonElement packaged, out string hash)
    {
        var packagedHash = packaged.ValueKind == JsonValueKind.Undefined ? null : packaged.GetProperty("hash").GetString();
        hash = (emitted.Hash ?? packagedHash)!;
        return hash is not null;
    }

    private static bool MatchesFile(string file, string expectedHash)
    {
        if (!File.Exists(file))
            return false;
        using var stream = File.OpenRead(file);
        return string.Equals(Convert.ToHexString(SHA256.HashData(stream)), expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadModule(string path, string packagePath)
    {
        var resource = "Jolt.Clr/" + packagePath["clr/".Length..];
        using var stream = Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"The CLR runtime module '{path}' was not packaged.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static IEnumerable<(string Path, JsonElement Entry)> DependencyClosure(IEnumerable<string> roots,
        IReadOnlyDictionary<string, EmitModule>? provided = null)
    {
        var paths = new Queue<string>(roots.Distinct(StringComparer.Ordinal));
        if (paths.Count == 0)
            yield break;

        var imports = PackagedImports.Value;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var verifyingLegacyClosure = false;
        while (paths.TryDequeue(out var path))
        {
            if (!seen.Add(path))
                continue;
            var hasPackaged = imports.TryGetProperty(path, out var entry);
            EmitModule? emitted = null;
            provided?.TryGetValue(path, out emitted);
            if (!hasPackaged && emitted is null)
                throw new InvalidDataException($"The CLR runtime module '{path}' was not provided by Emit or packaged with Jolt.");
            yield return (path, entry);
            // Matching bytes determine the provider's version. Follow that provider's edges,
            // including new helpers and cycles introduced after Jolt was packaged.
            if (emitted?.Dependencies is { } dependencies)
                foreach (var dependency in dependencies)
                    paths.Enqueue(dependency);
            else if (emitted?.Hash is { } hash && (!hasPackaged ||
                !string.Equals(hash, entry.GetProperty("hash").GetString(), StringComparison.OrdinalIgnoreCase)))
            {
                // Older Emit inventories recorded the complete closure without adjacency.
                // With differing bytes, validate the whole inventory once instead of guessing edges.
                if (!verifyingLegacyClosure)
                {
                    verifyingLegacyClosure = true;
                    foreach (var dependency in provided!.Keys)
                        paths.Enqueue(dependency);
                }
            }
            else if (hasPackaged)
                foreach (var dependency in entry.GetProperty("moduleDependencies").EnumerateArray())
                    paths.Enqueue(dependency.GetString()!);
        }
    }
}
