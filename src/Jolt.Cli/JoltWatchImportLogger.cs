using Microsoft.Build.Framework;

// Loaded by the selected SDK only while evaluating the watch graph.
public sealed class JoltWatchImportLogger : ILogger
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly HashSet<string> _imports = new(StringComparer.FromComparison(PathComparison));
    // The SDK and its workload packs share the dotnet installation.
    private readonly string _dotnet = Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(typeof(ILogger).Assembly.Location)!, "..", "..")) + Path.DirectorySeparatorChar;
    private readonly string _packages = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
        Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } configured ? configured :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"))) + Path.DirectorySeparatorChar;

    public LoggerVerbosity Verbosity { get; set; }
    public string? Parameters { get; set; }

    public void Initialize(IEventSource eventSource) => eventSource.AnyEventRaised += OnEvent;

    private void OnEvent(object sender, BuildEventArgs args)
    {
        if (args is ProjectImportedEventArgs { ImportIgnored: false, ImportedProjectFile: { Length: > 0 } path } &&
            !path.StartsWith(_dotnet, PathComparison) && !path.StartsWith(_packages, PathComparison))
            _imports.Add(path);
    }

    public void Shutdown() => File.WriteAllLines(Parameters!, _imports);
}
