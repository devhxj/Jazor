using System.Diagnostics;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

internal sealed class JoltDevelopmentModules(string projectDirectory, string generatedRoot, string configuration) : IDisposable
{
    private readonly ConcurrentDictionary<string, bool> _changes = new(PathComparer);
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(PathComparer);
    private readonly Dictionary<string, FileSystemWatcher> _importWatchers = new(PathComparer);
    // The SDK receives directory notifications before filtering watch items. Keep the
    // referenced projects' intermediate files off the web project's watched tree.
    private string? _developmentBuild;
    private Dictionary<string, string?>? _previous;
    private string? _project;
    private bool _pendingBuild;
    private string? _artifactsPath;
    private bool _projectGraphChanged;
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal Action? Changed { get; set; }
    internal string? ProjectInputs { get; private set; }

    private string GetDevelopmentBuild()
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0',
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(generatedRoot)), configuration))));
        try
        {
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Jolt", key)).FullName;
            // CreateDirectory also succeeds for an existing directory that the IDE cannot write to.
            using var probe = new FileStream(Path.Combine(directory, Guid.NewGuid().ToString("N")),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return directory;
        }
        catch (UnauthorizedAccessException)
        {
            // An IDE started with a restricted TEMP can still build in its project-owned output.
            return Path.Combine(generatedRoot, "development-build");
        }
    }

    internal async Task<bool> UpdateAsync(CancellationToken cancellationToken)
    {
        _project ??= Directory.EnumerateFiles(projectDirectory, "*.csproj").Single();
        var changes = new List<KeyValuePair<string, bool>>();
        foreach (var path in _changes.Keys)
            if (_changes.TryRemove(path, out var membership))
                changes.Add(new(path, membership));
        if (_previous is not null && changes.Count == 0 && !_pendingBuild)
            return true;

        Dictionary<string, string?> snapshot;
        try
        {
            // 修改已引用的项目可能引入尚未还原的包或新项目。先由真正的构建还原，
            // 再从该次构建的 artifacts 读取 NuGet 导入的 Compile / Watch 项。
            _projectGraphChanged |= _previous is not null && changes.Any(change =>
                IsBuildConfiguration(change.Key) && _previous.TryGetValue(change.Key, out var hash) && Hash(change.Key) != hash);
            if (_previous is null || !_projectGraphChanged && changes.Any(change => change.Value))
                snapshot = (await ReadGraphAsync(cancellationToken)).ToDictionary(path => path, Hash, PathComparer);
            else if (changes.Count == 0)
                snapshot = _previous!;
            else
            {
                snapshot = new(_previous!, PathComparer);
                foreach (var (path, _) in changes)
                    if (snapshot.ContainsKey(path))
                        snapshot[path] = Hash(path);
            }
        }
        catch
        {
            // 枚举或读取失败时保留这批事件，下次保存仍能刷新同一批 C# 输入。
            foreach (var (path, membership) in changes)
                _changes.AddOrUpdate(path, membership, (_, current) => current || membership);
            throw;
        }
        if (_previous is null)
        {
            // The host's initial build has already emitted the ordinary C# modules.
            _previous = snapshot;
            return true;
        }
        if (!_pendingBuild && !_projectGraphChanged && _previous.Count == snapshot.Count && _previous.All(entry => snapshot.TryGetValue(entry.Key, out var hash) && hash == entry.Value))
            return true;

        // Keep rebuild outputs away from the running host and exclude them from the source watcher.
        _previous = snapshot;
        _pendingBuild = true;
        _developmentBuild ??= GetDevelopmentBuild();
        var projectInputs = Path.Combine(_developmentBuild, "project.inputs");
        var (exitCode, _, _) = await RunAsync(["build", _project, "-c", configuration, "--nologo", "--artifacts-path",
            _developmentBuild, "-p:_JoltRefreshModules=true", $"-p:_JoltDevelopmentProjectInputs={projectInputs}"], capture: false, cancellationToken);
        if (exitCode != 0)
            return false;
        _artifactsPath = _developmentBuild;
        if (_projectGraphChanged)
        {
            var paths = await ReadGraphAsync(cancellationToken);
            // 构建期间已登记的修改仍要和构建前的内容对比，只给新增的输入取初值。
            _previous = paths.ToDictionary(path => path, path => snapshot.TryGetValue(path, out var hash) ? hash : Hash(path), PathComparer);
            _projectGraphChanged = false;
        }
        ProjectInputs = projectInputs;
        _pendingBuild = false;
        return true;
    }

    private async Task<string[]> ReadGraphAsync(CancellationToken cancellationToken)
    {
        // dotnet watch --list 会隐式 /restore。组件宿主已完成构建，查图只需 SDK 的
        // GenerateWatchList，不能用开发工具继承的 NuGet 缓存改写引用项目的 obj。
        var targets = Path.Combine(AppContext.BaseDirectory, "Jolt.Watch.targets");
        var directory = Directory.CreateDirectory(Path.Combine(generatedRoot, "cache", "dotnet")).FullName;
        var list = Path.Combine(directory, $"watch-{Guid.NewGuid():N}.json");
        var imports = Path.ChangeExtension(list, ".imports");
        var arguments = new List<string> { "msbuild", _project!, "-nologo", "-v:q", "-nr:false", "-t:GenerateWatchList",
            "-p:DotNetWatchBuild=true", "-p:DesignTimeBuild=true", "-p:DotNetWatchContentFiles=false",
            $"-p:Configuration={configuration}", $"-p:_DotNetWatchListFile={list}",
            $"-logger:JoltWatchImportLogger,{typeof(JoltDevelopmentModules).Assembly.Location};{imports}",
            $"-p:CustomAfterMicrosoftCommonTargets={targets}", $"-p:CustomAfterMicrosoftCommonCrossTargetingTargets={targets}" };
        var inputs = Path.Combine(projectDirectory, ".jazor", "project.inputs");
        if (_artifactsPath is null && File.Exists(inputs))
        {
            const string prefix = "artifacts|";
            _artifactsPath = File.ReadLines(inputs).FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
        }
        if (_artifactsPath is not null)
            arguments.Add($"-p:ArtifactsPath={_artifactsPath}");
        try
        {
            var (exitCode, output, error) = await RunAsync(arguments.ToArray(), capture: true, cancellationToken);
            if (exitCode != 0)
                throw new InvalidOperationException($"GenerateWatchList exited with code {exitCode}.{Environment.NewLine}{error}{output}".TrimEnd());
            if (error.Length != 0)
                Console.Error.Write(error);
            using var graph = JsonDocument.Parse(await File.ReadAllBytesAsync(list, cancellationToken));
            var paths = graph.RootElement.GetProperty("Projects").EnumerateObject()
                .SelectMany(project => project.Value.GetProperty("Files").EnumerateArray())
                .Select(file => file.GetString()!)
                .Where(path => Path.IsPathFullyQualified(path) && (IsBuildConfiguration(path) || Path.GetExtension(path) == ".cs"))
                .Where(path => !IsIgnoredPath(path))
                .Distinct(PathComparer).ToArray();
            WatchDirectories(paths);
            var configurations = File.ReadLines(imports).Where(path => IsBuildConfiguration(path) && !IsIgnoredPath(path))
                .Distinct(PathComparer).ToArray();
            WatchImports(configurations);
            return paths.Concat(configurations).Distinct(PathComparer).ToArray();
        }
        finally
        {
            File.Delete(list);
            File.Delete(imports);
        }
    }

    private static string? Hash(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(string[] arguments, bool capture, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            WorkingDirectory = projectDirectory,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture
        };
        // The SDK uses this switch to emit ProjectImported events even at quiet verbosity.
        if (capture)
            start.Environment["MSBUILDLOGIMPORTS"] = "1";
        // Keep the watch-list query in its project-owned cache even with a restricted IDE TEMP.
        var temp = Directory.CreateDirectory(capture ? Path.Combine(generatedRoot, "cache", "dotnet", "tmp")
            : Path.Combine(_developmentBuild!, "tmp")).FullName;
        if (OperatingSystem.IsWindows())
            start.Environment["TMP"] = start.Environment["TEMP"] = temp;
        else
            start.Environment["TMPDIR"] = temp;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not refresh the Jazor C# modules.");
        try
        {
            var output = capture ? child.StandardOutput.ReadToEndAsync(cancellationToken) : Task.FromResult("");
            var error = capture ? child.StandardError.ReadToEndAsync(cancellationToken) : Task.FromResult("");
            await child.WaitForExitAsync(cancellationToken);
            return (child.ExitCode, await output, await error);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
            }
        }
    }

    private void WatchImports(IEnumerable<string> paths)
    {
        var needed = paths.Where(path => !_watchers.Keys.Any(root => IsWithin(root, path))).ToHashSet(PathComparer);
        foreach (var path in _importWatchers.Keys.Where(path => !needed.Contains(path)).ToArray())
        {
            _importWatchers[path].Dispose();
            _importWatchers.Remove(path);
        }
        foreach (var path in needed.Where(path => !_importWatchers.ContainsKey(path)))
        {
            var watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path));
            watcher.Changed += (_, _) => Record(path, membership: false);
            watcher.Created += (_, _) => Record(path, membership: true);
            watcher.Deleted += (_, _) => Record(path, membership: true);
            watcher.Renamed += (_, _) => Record(path, membership: true);
            watcher.EnableRaisingEvents = true;
            _importWatchers.Add(path, watcher);
        }
    }

    private void WatchDirectories(IEnumerable<string> paths)
    {
        foreach (var directory in paths.Select(Path.GetDirectoryName).OfType<string>().Distinct(PathComparer)
            .OrderBy(directory => directory.Length))
        {
            if (!Directory.Exists(directory) || _watchers.Keys.Any(root => IsWithin(root, directory)))
                continue;
            var watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
            };
            watcher.Changed += (_, args) => Record(args.FullPath, membership: false);
            watcher.Created += (_, args) => Record(args.FullPath, membership: true);
            watcher.Deleted += (_, args) => Record(args.FullPath, membership: true);
            watcher.Renamed += (_, args) =>
            {
                Record(args.OldFullPath, membership: true);
                Record(args.FullPath, membership: true);
            };
            watcher.Error += (_, _) =>
            {
                _changes[directory] = true;
                Changed?.Invoke();
            };
            _watchers.Add(directory, watcher);
            watcher.EnableRaisingEvents = true;
        }
    }

    private void Record(string path, bool membership)
    {
        if (IsIgnoredPath(path))
            return;
        var extension = Path.GetExtension(path);
        if (extension != ".cs" && !IsBuildConfiguration(path) && !(membership && (extension.Length == 0 || Directory.Exists(path))))
            return;

        // Create, delete, and rename may change SDK glob membership. A normal
        // save rehashes just the changed inputs from the evaluated watch list.
        _changes.AddOrUpdate(path, membership, (_, previous) => previous || membership);
        Changed?.Invoke();
    }

    private static bool IsBuildConfiguration(string path) => Path.GetExtension(path).ToLowerInvariant() is ".csproj" or ".props" or ".targets";

    private bool IsIgnoredPath(string path) => IsWithin(generatedRoot, path) || _developmentBuild is { } build && IsWithin(build, path) ||
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj" or "node_modules" or ".git");

    private static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers.Values)
            watcher.Dispose();
        foreach (var watcher in _importWatchers.Values)
            watcher.Dispose();
    }
}
