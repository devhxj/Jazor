using System.Diagnostics;
using System.Text.Json;

if (args is not [var apphost])
    throw new ArgumentException("Pass the path to the built Jolt CLI apphost.");

apphost = Path.GetFullPath(apphost);
var project = Directory.CreateDirectory(Path.Combine(".tmp", $"jolt-incremental-build-{Guid.NewGuid():N}")).FullName;
var output = Path.Combine(project, ".jazor");
var component = Path.Combine(project, "First.jazor");
try
{
    await File.WriteAllTextAsync(Path.Combine(project, "Second.jazor"), "<section>Independent component</section>");
    await File.WriteAllTextAsync(component, """<section title="initial">Hello</section>""");
    await Build("Compiled 2 component(s)");
    await Build("Reusing built Jolt components.");
    await File.WriteAllTextAsync(component, """<section title="changed">Hello</section>""");
    await Build("Compiled 1 of 2 component(s)");
    var inventory = Path.Combine(output, "jolt.modules.json");
    using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(inventory));
    var paths = manifest.RootElement.EnumerateArray().Select(path => path.GetString()!);
    var files = paths.Append("jolt.modules.json").ToDictionary(path => path, path => File.ReadAllBytes(Path.Combine(output, path)));
    Directory.Delete(output, recursive: true);
    await Build("Compiled 2 component(s)");
    foreach (var (path, expected) in files)
        if (!expected.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(output, path))))
            throw new InvalidOperationException($"Incremental output differs from a fresh build at {path}.");

    // The corrupt file belongs to the unchanged component and would otherwise be reused.
    var map = Path.Combine(output, "Second.mjs.map");
    await File.WriteAllTextAsync(map, "{}");
    await File.WriteAllTextAsync(component, """<section title="changed">Updated</section>""");
    await Build("Compiled 2 component(s)");
    if (!files["Second.mjs.map"].AsSpan().SequenceEqual(File.ReadAllBytes(map)))
        throw new InvalidOperationException("The full rebuild failed to repair the unchanged component's map.");

    await File.AppendAllTextAsync(component, "\n@code { [Parameter] public string Caption { get; set; } = \"\"; }");
    await Build("Compiled 2 component(s)");
    await File.WriteAllTextAsync(Path.Combine(project, "_Imports.jazor"), "@using System.Text");
    await Build("Compiled 2 component(s)");
    await File.WriteAllTextAsync(Path.Combine(output, "cache", "jolt", "compilation.sha256"), "first\nsecond\n{");
    await Build("Compiled 2 component(s)");

    var successful = await File.ReadAllBytesAsync(Path.Combine(output, "First.mjs"));
    var source = await File.ReadAllTextAsync(component);
    await File.WriteAllTextAsync(component, source.Replace("Updated", "@MissingMember", StringComparison.Ordinal));
    await Build("CS0103", exitCode: 1);
    if (!successful.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(output, "First.mjs"))))
        throw new InvalidOperationException("A failed edit replaced the last successful component.");
    await File.WriteAllTextAsync(component, source);
    await Build("Reusing built Jolt components.");
}
finally
{
    Directory.Delete(project, recursive: true);
}

async Task Build(string expected, int exitCode = 0)
{
    var start = new ProcessStartInfo(apphost)
    {
        WorkingDirectory = project,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    start.ArgumentList.Add("build");
    start.Environment["JAZOR_GENERATED_ROOT"] = output;
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Jolt CLI.");
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    var log = await stdout + await stderr;
    Console.WriteLine(log.TrimEnd());
    if (process.ExitCode != exitCode || !log.Contains(expected, StringComparison.Ordinal))
        throw new InvalidOperationException($"Expected build exit code {exitCode} and output containing '{expected}'.");
}
