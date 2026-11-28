using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jazor.Common;
using Jolt.Compiler;

internal static class JoltOutput
{
    private sealed record ComponentFiles(string Project, string Output, Dictionary<string, OutputFile> Files);
    private static readonly ConditionalWeakTable<JoltModule, ComponentFiles> PreparedComponents = new();

    internal sealed class OutputFile(string content)
    {
        public byte[] Bytes { get; } = Encoding.UTF8.GetBytes(content);
        public byte[] Hash => field ??= SHA256.HashData(Bytes);
    }

    public static async Task WriteAsync(string project, string output, IReadOnlyList<JoltModule> modules, CancellationToken token,
        string? routerModule = null, JoltCompilationCache.Inputs? compilationInputs = null)
    {
        var files = new Dictionary<string, OutputFile>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            token.ThrowIfCancellationRequested();
            // Incremental compilation retains module identity. Declaration maps also depend on both roots.
            var prepared = PreparedComponents.GetValue(module, PrepareComponent);
            if (prepared.Project != project || prepared.Output != output)
                prepared = PrepareComponent(module);
            foreach (var (path, content) in prepared.Files)
                files.Add(path, content);
        }

        if (routerModule is not null)
        {
            files.Add(JoltCompileResult.RouterModulePath, new(routerModule));
            files.Add(Path.ChangeExtension(JoltCompileResult.RouterModulePath, ".d.mts"),
                new("import type { RouteRecordRaw } from 'vue-router';\nexport declare const routes: RouteRecordRaw[];\n"));
        }
        await WriteFilesAsync(output, "jolt.modules.json", files, null, token, modules.SelectMany(module => module.ClrImports),
            compilationInputs is null ? null : (compilationInputs.Fingerprint,
                JoltCompilationCache.Describe(modules, routerModule is not null, compilationInputs)));

        ComponentFiles PrepareComponent(JoltModule module)
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            if (module.ScopedCss is { } css)
                texts.Add(Path.ChangeExtension(module.Path, ".jolt.css"), css);
            // Write the map before its module so Vite sees consistent debugger data.
            texts.Add(module.Path + ".map", module.SourceMap);
            var source = Path.GetFullPath(Path.ChangeExtension(module.Path, ".jazor"), project);
            var directory = Path.GetDirectoryName(Path.GetFullPath(module.Path, output))!;
            var relativeSource = Path.GetRelativePath(directory, source).Replace(Path.DirectorySeparatorChar, '/');
            AddDeclaration(texts, Path.ChangeExtension(module.Path, ".d.mts"), module, relativeSource);
            AddDeclaration(texts, Path.ChangeExtension(module.Path, ".d.jazor.ts"), module, relativeSource);
            texts.Add(module.Path, module.Content);
            return new(project, output, texts.ToDictionary(file => file.Key, file => new OutputFile(file.Value), StringComparer.Ordinal));
        }
    }

    internal static void AddDeclaration(Dictionary<string, string> files, string path, JoltModule module, string? source)
    {
        var name = Path.GetFileName(path);
        var map = source is null ? null : module.CreateTypeScriptSourceMap(name, source);
        if (map is not null)
            files.Add(path + ".map", map);
        files.Add(path, map is null ? module.TypeScriptDeclaration :
            module.TypeScriptDeclaration + DeclarationMapComment(path));
    }

    internal static string DeclarationMapComment(string path) => "\n//# sourceMappingURL=" + Path.GetFileName(path) + ".map\n";

    internal static Task WriteFilesAsync(string output, string manifestName,
        Dictionary<string, string> files, IReadOnlyDictionary<string, byte[]> assets, CancellationToken token) =>
        WriteFilesAsync(output, manifestName,
            files.ToDictionary(file => file.Key, file => new OutputFile(file.Value), StringComparer.Ordinal), assets, token);

    private static async Task WriteFilesAsync(string output, string manifestName,
        Dictionary<string, OutputFile> files, IReadOnlyDictionary<string, byte[]>? assets, CancellationToken token,
        IEnumerable<string>? clrImports = null, (string Inputs, string Description)? build = null)
    {
        Directory.CreateDirectory(output);
        var manifest = Path.Combine(output, manifestName);
        using var lease = await GeneratedOutputLease.OpenAsync(output, FileAccess.ReadWrite, token);
        var earlier = File.Exists(manifest)
            ? JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(manifest, token)) ?? []
            : [];
        var diskComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var owned = new SortedSet<string>(earlier, diskComparer);
        var emitOwned = new HashSet<string>(diskComparer);
        IReadOnlyDictionary<string, JoltClrRuntime.EmitModule> emitClr = new Dictionary<string, JoltClrRuntime.EmitModule>();
        var emitManifest = Path.Combine(output, "jazor.modules.json");
        if (assets is null && File.Exists(emitManifest))
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(emitManifest, token));
            emitClr = JoltClrRuntime.ReadEmitModules(document.RootElement);
            emitOwned.UnionWith(emitClr.Keys);
            foreach (var group in new[] { "modules", "assets" })
                if (document.RootElement.TryGetProperty(group, out var entries))
                    foreach (var entry in entries.EnumerateArray())
                    {
                        emitOwned.Add(entry.GetProperty("path").GetString()!);
                        if (entry.TryGetProperty("sourceMap", out var map) && map.GetString() is { } mapPath)
                            emitOwned.Add(mapPath);
                    }
        }
        var (componentClr, repairs) = JoltClrRuntime.PlanOutput(output, clrImports ?? [], emitClr, token);
        foreach (var (path, content) in componentClr)
            files.Add(path, new(content));
        var current = new SortedSet<string>(files.Keys.Concat(assets?.Keys ?? []), StringComparer.Ordinal);
        if (current.FirstOrDefault(emitOwned.Contains) is { } conflict)
            throw new IOException($"Jolt and Jazor both generate '{conflict}'. Choose distinct module paths.");
        if (assets is null)
        {
            // Older build manifests only tracked the .mjs, whose map was implicit.
            foreach (var module in earlier.Where(path => path.EndsWith(".mjs", StringComparison.Ordinal)))
                owned.Add(module + ".map");
            foreach (var path in owned)
                if (!path.EndsWith(".mjs", StringComparison.Ordinal) && !path.EndsWith(".mjs.map", StringComparison.Ordinal) &&
                    !path.EndsWith(".jolt.css", StringComparison.Ordinal) && !path.EndsWith(".d.mts", StringComparison.Ordinal) &&
                    !path.EndsWith(".d.mts.map", StringComparison.Ordinal) && !path.EndsWith(".d.jazor.ts", StringComparison.Ordinal) &&
                    !path.EndsWith(".d.jazor.ts.map", StringComparison.Ordinal) &&
                    !((path.StartsWith("clr/", StringComparison.Ordinal) || path.StartsWith(".jolt-runtime/clr/", StringComparison.Ordinal)) &&
                      path.EndsWith(".js", StringComparison.Ordinal)))
                    throw new InvalidDataException($"Invalid module in {manifest}: {path}");
        }
        if (OperatingSystem.IsWindows() && current.Count != current.Distinct(diskComparer).Count())
            throw new IOException("Jolt output paths differ only by case on Windows.");
        foreach (var path in current.Where(path => !owned.Contains(path)))
        {
            var file = Resolve(output, path);
            // Emit can release a helper that a component still uses. Adopt its existing bytes
            // only when they match the packaged runtime, leaving unrelated output untouched.
            if (File.Exists(file) && !(componentClr.TryGetValue(path, out var content) &&
                await File.ReadAllTextAsync(file, token) == content))
                throw new IOException($"Jolt output would replace an existing file at '{file}'.");
        }

        // Record ownership before replacing files so a retry can recover a partial write.
        var obsolete = owned.Except(current, diskComparer).Where(path => !emitOwned.Contains(path)).ToArray();
        // A case-only rename must update the directory entry even for byte-identical files.
        // Do this before merging ownership so retrying with the old manifest is idempotent.
        foreach (var path in current)
            if (owned.TryGetValue(path, out var previous) && previous != path)
                RenamePathCasing(Resolve(output, previous), Resolve(output, path));
        owned.UnionWith(current);
        var comparisonBuffer = ArrayPool<byte>.Shared.Rent(32 * 1024);
        try
        {
            await WriteBytes(manifestName, JsonSerializer.SerializeToUtf8Bytes(owned.Order(StringComparer.Ordinal)));
            foreach (var (path, content) in files)
                await WriteBytes(path, content.Bytes);
            foreach (var (path, content) in repairs)
                await WriteBytes(path, Encoding.UTF8.GetBytes(content));
            if (assets is not null)
                foreach (var (path, content) in assets)
                    await WriteBytes(path, content);
            foreach (var path in obsolete)
                File.Delete(Resolve(output, path));
            var retiredRuntime = Resolve(output, assets is null ? ".jolt-runtime" : "components/.jolt-runtime");
            if (Directory.Exists(retiredRuntime))
                RemoveEmptyDirectories(new DirectoryInfo(retiredRuntime));
            var inventory = JsonSerializer.SerializeToUtf8Bytes(current);
            await WriteBytes(manifestName, inventory);
            if (build is { } verified)
            {
                var stamp = JoltCompilationCache.Stamp(output);
                Directory.CreateDirectory(Path.GetDirectoryName(stamp)!);
                await WriteBytes(Path.GetRelativePath(output, stamp), Encoding.UTF8.GetBytes(
                    verified.Inputs + "\n" + JoltCompilationCache.CommittedHash(output, verified.Description, inventory, current, files, token)
                    + "\n" + verified.Description));
            }
        }
        finally { ArrayPool<byte>.Shared.Return(comparisonBuffer); }

        // 清单只授权删除已生成的文件。升级时保留旧目录中的用户文件和链接。
        static void RemoveEmptyDirectories(DirectoryInfo directory)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                return;
            foreach (var child in directory.EnumerateDirectories())
                RemoveEmptyDirectories(child);
            if (!directory.EnumerateFileSystemInfos().Any())
                directory.Delete();
        }

        async Task WriteBytes(string relative, byte[] content)
        {
            token.ThrowIfCancellationRequested();
            var file = Resolve(output, relative);
            if (FileMatches(file, content, comparisonBuffer))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporary, content, token);
                File.Move(temporary, file, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
    }

    private static bool FileMatches(string path, ReadOnlySpan<byte> content, byte[] buffer)
    {
        // Compare actual bytes under the output lease, including replacements with the same size or timestamp.
        if (new FileInfo(path) is not { Exists: true } info || info.Length != content.Length)
            return false;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0);
        while (!content.IsEmpty)
        {
            var count = file.Read(buffer.AsSpan(0, Math.Min(content.Length, buffer.Length)));
            if (count == 0 || !content[..count].SequenceEqual(buffer.AsSpan(0, count)))
                return false;
            content = content[count..];
        }
        return file.Length == file.Position;
    }

    private static void RenamePathCasing(string previous, string current)
    {
        var previousDirectory = Path.GetDirectoryName(previous)!;
        var currentDirectory = Path.GetDirectoryName(current)!;
        if (previousDirectory != currentDirectory)
            RenamePathCasing(previousDirectory, currentDirectory);
        if (Path.GetFileName(previous) == Path.GetFileName(current))
            return;
        if (Directory.Exists(previous))
            Directory.Move(previous, current);
        else if (File.Exists(previous))
            File.Move(previous, current);
    }

    internal static string Resolve(string output, string relative)
    {
        var file = Path.GetFullPath(relative, output);
        var path = Path.GetRelativePath(output, file);
        if (Path.IsPathRooted(path) || path.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || path == "..")
            throw new InvalidDataException($"Invalid output path {relative}.");
        return file;
    }
}
