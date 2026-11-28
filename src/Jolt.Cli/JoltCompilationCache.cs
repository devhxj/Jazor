using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jazor.Common;
using Jolt.Compiler;
using Microsoft.CodeAnalysis.CSharp;

internal static class JoltCompilationCache
{
    internal sealed record Inputs(string Project, string OptionsFingerprint, IReadOnlyList<JoltSource> Sources)
    {
        internal string Fingerprint => JoltCompileOptions.Fingerprint(OptionsFingerprint, Sources);
    }

    internal sealed record VerifiedBuild(IReadOnlyList<JoltSource> Sources, JoltCompileResult? Result, bool IsCurrent);

    // JS、声明、样式和路由从已物化的文件直接读取。这里只保留还原编译器模块所需的信息。
    private sealed record ModuleInfo(string Name, string Path, IReadOnlyList<string> ClrImports,
        IReadOnlyList<string> VueImports, bool HasCss, string? DeclarationSource);
    private sealed record BuildInfo(ModuleInfo[] Modules, bool HasRouter, Guid Writer, Inputs Inputs);
    private static readonly ConditionalWeakTable<JoltModule, ModuleInfo> ModuleDescriptions = new();

    internal static string Describe(IReadOnlyList<JoltModule> modules, bool hasRouter, Inputs inputs) =>
        JsonSerializer.Serialize(new BuildInfo(modules.Select(module => ModuleDescriptions.GetValue(module,
            static module => new ModuleInfo(module.Name, module.Path, module.ClrImports, module.LocalVueImports,
                module.ScopedCss is not null, DeclarationSource(module)))).ToArray(),
            hasRouter, typeof(JoltCompilationCache).Module.ModuleVersionId, inputs));

    private static string? DeclarationSource(JoltModule module)
    {
        if (module.TypeScriptSourceMap is not { } map)
            return null;
        using var document = JsonDocument.Parse(map);
        return document.RootElement.GetProperty("sources")[0].GetString();
    }

    internal static string Stamp(string output) => Path.Combine(output, "cache", "jolt", "compilation.sha256");

    internal static async ValueTask<VerifiedBuild?> ReadAsync(string output, Inputs current, CancellationToken token,
        bool allowStaticEdit, bool restoreCurrent, CSharpParseOptions? parseOptions = null)
    {
        var stamp = Stamp(output);
        if (!File.Exists(stamp))
            return null;
        // Compare under the writer's lease so a session cannot accept a partial rebuild.
        Dictionary<string, byte[]>? contents;
        BuildInfo build;
        bool isCurrent;
        using (await GeneratedOutputLease.OpenAsync(output, FileAccess.Read, token))
        {
            if (File.ReadAllLines(stamp) is not [var inputs, var outputs, var metadata] ||
                Deserialize(metadata) is not { Inputs: { Sources: not null } earlier, Modules: not null } previous ||
                previous.Writer != typeof(JoltCompilationCache).Module.ModuleVersionId ||
                earlier.OptionsFingerprint != current.OptionsFingerprint || earlier.Project != current.Project)
                return null;
            build = previous;
            isCurrent = earlier.Sources.SequenceEqual(current.Sources);
            if (inputs != earlier.Fingerprint)
                return null;
            if (!isCurrent && (!allowStaticEdit || !CanUpdate(earlier.Sources, current.Sources, parseOptions)))
                return null;
            contents = !isCurrent || restoreCurrent ? new(StringComparer.Ordinal) : null;
            var emitted = ReadEmitManifest(output);
            if (outputs != OutputHash(output, metadata, emitted, token, contents))
                return null;
            if (emitted is not null)
            {
                using var manifest = JsonDocument.Parse(emitted);
                var clrModules = JoltClrRuntime.ReadEmitModules(manifest.RootElement);
                if (clrModules.Count != 0 &&
                    !JoltClrRuntime.ValidateSharedModules(output, build.Modules.SelectMany(module => module.ClrImports), clrModules, token))
                    return null;
            }
        }
        // Keep the prior text for the changed component and reuse the loader's parsed trees for the rest.
        var sources = isCurrent ? current.Sources : build.Inputs.Sources.Zip(current.Sources,
            (before, after) => before == after ? after : before).ToArray();
        return new(sources, contents is null ? null : Restore(build, contents), isCurrent);
    }

    private static BuildInfo? Deserialize(string metadata)
    {
        try
        {
            return JsonSerializer.Deserialize<BuildInfo>(metadata);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool CanUpdate(IReadOnlyList<JoltSource> earlier, IReadOnlyList<JoltSource> current,
        CSharpParseOptions? parseOptions)
    {
        if (earlier.Count != current.Count)
            return false;
        var changes = earlier.Zip(current).Where(pair => pair.First != pair.Second).Take(2).ToArray();
        return changes is [{ First: var before, Second: var after }] &&
            before.Path == after.Path && JoltDevCompilation.IsStaticEdit(before, after, parseOptions: parseOptions);
    }

    private static JoltCompileResult Restore(BuildInfo build, Dictionary<string, byte[]> contents)
    {
        var modules = build.Modules.Select(info =>
        {
            var path = info.Path;
            var declarationPath = Path.ChangeExtension(path, ".d.mts");
            var declaration = Read(declarationPath);
            string? map = null;
            if (info.DeclarationSource is { } source)
            {
                declaration = declaration[..^JoltOutput.DeclarationMapComment(declarationPath).Length];
                map = JoltModule.RelocateDeclarationMap(Read(declarationPath + ".map"), "", source);
            }
            return new JoltModule(info.Name, path, Read(path), Read(path + ".map"))
            {
                ClrImports = info.ClrImports,
                LocalVueImports = info.VueImports,
                TypeScriptSourceMap = map,
                TypeScriptDeclaration = declaration,
                ScopedCss = info.HasCss ? Read(Path.ChangeExtension(path, ".jolt.css")) : null,
            };
        }).ToArray();
        return new(modules, []) { RouterModule = build.HasRouter ? Read(JoltCompileResult.RouterModulePath) : null };

        string Read(string path) => Encoding.UTF8.GetString(contents[path]);
    }

    private static string? OutputHash(string output, string description, byte[]? emitted, CancellationToken token,
        Dictionary<string, byte[]>? contents = null)
    {
        var manifest = Path.Combine(output, "jolt.modules.json");
        if (!File.Exists(manifest))
            return null;
        var inventory = File.ReadAllBytes(manifest);
        using var digest = BeginOutputHash(description, inventory, emitted);
        foreach (var relative in JsonSerializer.Deserialize<string[]>(inventory) ?? [])
        {
            token.ThrowIfCancellationRequested();
            var path = JoltOutput.Resolve(output, relative);
            if (!File.Exists(path))
                return null;
            if (contents is null)
            {
                using var file = File.OpenRead(path);
                digest.AppendData(SHA256.HashData(file));
            }
            else
            {
                // 只恢复本次校验过的字节，其他进程随后发布新一代文件也不会混入会话。
                var bytes = File.ReadAllBytes(path);
                digest.AppendData(SHA256.HashData(bytes));
                contents.Add(relative, bytes);
            }
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }

    private static byte[]? ReadEmitManifest(string output)
    {
        var emitted = Path.Combine(output, "jazor.modules.json");
        return File.Exists(emitted) ? File.ReadAllBytes(emitted) : null;
    }

    private static IncrementalHash BeginOutputHash(string description, byte[] inventory, byte[]? emitted)
    {
        // 在共享锁内读取另一生产者的清单。读者 hash 实际文件，写者 hash 最终已落盘的字节。
        var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(description)));
        digest.AppendData(SHA256.HashData(inventory));
        if (emitted is not null)
            digest.AppendData(SHA256.HashData(emitted));
        return digest;
    }

    internal static string CommittedHash(string output, string description, byte[] inventory, IEnumerable<string> paths,
        IReadOnlyDictionary<string, JoltOutput.OutputFile> files, CancellationToken token)
    {
        using var digest = BeginOutputHash(description, inventory, ReadEmitManifest(output));
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            digest.AppendData(files[path].Hash);
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }
}
