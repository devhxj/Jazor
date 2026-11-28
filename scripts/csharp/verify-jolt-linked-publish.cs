using System.Diagnostics;

var root = new FileInfo(GetScriptPath()).Directory!.Parent!.Parent!.FullName;
if (args.Length is < 1 or > 2)
    throw new ArgumentException("Pass the path to the Jolt.Cli apphost built with CETCompat=false and, optionally, a restored Jolt.Counter node_modules directory.");

var host = Path.GetFullPath(args[0]);
var targets = Path.Combine(root, "src", "Jazor", "build", "Jazor.Jolt.targets");
var fixture = Path.Combine(root, "samples", "Jolt.Counter");
var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"jolt-linked-publish-{Guid.NewGuid():N}")).FullName;
Console.WriteLine(scratch);
try
{
    var project = Directory.CreateDirectory(Path.Combine(scratch, "app")).FullName;
    Directory.CreateDirectory(Path.Combine(project, ".jazor"));
    var linkedSource = Path.Combine(scratch, "shared.ts");
    var watchedSource = Path.Combine(scratch, "plugin-message.txt");
    var publishDirectory = Path.Combine(scratch, "publish");
    var stamp = Path.Combine(project, "obj", "Release", "net11.0", "jolt.bundle");
    File.Copy(Path.Combine(fixture, "package.json"), Path.Combine(project, "package.json"));
    File.Copy(Path.Combine(fixture, "pnpm-lock.yaml"), Path.Combine(project, "pnpm-lock.yaml"));
    if (args.Length == 2)
    {
        // Copy the restored fixture so Vite's scratch files stay inside this test.
        var restored = Path.GetFullPath(args[1]);
        foreach (var source in Directory.EnumerateFiles(restored, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(project, "node_modules", Path.GetRelativePath(restored, source));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination);
        }
    }
    File.Copy(Path.Combine(root, "global.json"), Path.Combine(scratch, "global.json"));
    await File.WriteAllTextAsync(Path.Combine(project, "Linked.csproj"), $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <JazorDir>.jazor</JazorDir>
          </PropertyGroup>
          <ItemGroup>
            <None Include="../shared.ts" Link="shared.ts" />
          </ItemGroup>
          <Import Project="{System.Security.SecurityElement.Escape(targets)}" />
        </Project>
        """);
    await File.WriteAllTextAsync(Path.Combine(project, "index.html"),
        """<!doctype html><script type="module" src="/app.ts"></script>""");
    await File.WriteAllTextAsync(Path.Combine(project, "app.ts"),
        """
        import "./theme.css";
        import { message } from "../shared";
        import pluginMessage from "virtual:plugin-message";
        const data = import.meta.glob("./cards/*.payload", { eager: true, query: "?raw", import: "default" });
        document.body.textContent = [message, pluginMessage, ...Object.values(data)].join(" ");
        """);
    await File.WriteAllTextAsync(Path.Combine(project, "theme.css"),
        """
        @font-face { font-family: Fixture; src: url("./fixture.woff?no-inline"); }
        body { background-image: url("./art.svg"), url("./initially-missing.svg"); font-family: Fixture; }
        """);
    await File.WriteAllTextAsync(Path.Combine(project, "vite.config.js"),
        """
        import { readFile } from "node:fs/promises";
        import { relative } from "node:path";
        import { fileURLToPath } from "node:url";

        const message = fileURLToPath(new URL("../plugin-message.txt", import.meta.url));
        export default {
            publicDir: "downloads",
            plugins: [{
                name: "plugin-message",
                resolveId(id) {
                    if (id === "virtual:plugin-message") return "\0" + id;
                },
                load: {
                    handler(id) {
                        if (id === "\0virtual:plugin-message") return "export default '';";
                    },
                },
                transform: {
                    order: "pre",
                    async handler(_, id) {
                        if (id !== "\0virtual:plugin-message") return;
                        this.addWatchFile(relative(process.cwd(), message));
                        return "export default " + JSON.stringify(await readFile(message, "utf8")) + ";";
                    },
                },
            }],
        };
        """);
    var asset = Path.Combine(project, "art.svg");
    var font = Path.Combine(project, "fixture.woff");
    await File.WriteAllTextAsync(asset, Svg("red"));
    await File.WriteAllBytesAsync(font, [119, 79, 70, 70, 0]);
    await File.WriteAllTextAsync(linkedSource, """export const message = "linked-publish-initial";""");
    await File.WriteAllTextAsync(watchedSource, "plugin-watch-publish-initial");
    await PublishAsync("initial");
    RequirePublished("linked-publish-initial");
    RequirePublished("plugin-watch-publish-initial");
    var initialStamp = File.GetLastWriteTimeUtc(stamp);

    await PublishAsync("unchanged");
    RequirePublished("linked-publish-initial");
    if (File.GetLastWriteTimeUtc(stamp) != initialStamp)
        throw new InvalidOperationException("An unchanged publish reran the bundle target.");

    await File.WriteAllTextAsync(linkedSource, """export const message = "linked-publish-updated";""");
    await PublishAsync("linked edit");
    RequirePublished("linked-publish-updated");
    var updatedStamp = File.GetLastWriteTimeUtc(stamp);
    if (updatedStamp <= initialStamp)
        throw new InvalidOperationException("Editing the linked source did not rerun the bundle target.");

    await PublishAsync("unchanged after linked edit");
    RequirePublished("linked-publish-updated");
    if (File.GetLastWriteTimeUtc(stamp) != updatedStamp)
        throw new InvalidOperationException("An unchanged publish reran the bundle target after the linked edit.");

    await File.WriteAllTextAsync(watchedSource, "plugin-watch-publish-updated");
    await PublishAsync("relative plugin watch file edit");
    RequirePublished("plugin-watch-publish-updated");
    updatedStamp = File.GetLastWriteTimeUtc(stamp);

    await File.WriteAllTextAsync(asset, Svg("blue"));
    await PublishAsync("CSS asset edit");
    var assetStamp = File.GetLastWriteTimeUtc(stamp);
    if (assetStamp <= updatedStamp || !PublishedCss().Contains("blue", StringComparison.Ordinal))
        throw new InvalidOperationException("Editing the CSS asset did not update the published inline SVG.");
    await PublishAsync("unchanged after asset edit");
    if (File.GetLastWriteTimeUtc(stamp) != assetStamp)
        throw new InvalidOperationException("An unchanged publish reran the bundle target after the asset edit.");
    File.Delete(asset);
    await PublishAsync("CSS asset removal");
    if (File.GetLastWriteTimeUtc(stamp) <= assetStamp || PublishedCss().Contains("blue", StringComparison.Ordinal))
        throw new InvalidOperationException("Removing the CSS asset did not invalidate the bundle.");
    var removalStamp = File.GetLastWriteTimeUtc(stamp);
    await PublishAsync("unchanged after CSS asset removal");
    if (File.GetLastWriteTimeUtc(stamp) != removalStamp)
        throw new InvalidOperationException("An unchanged missing CSS asset reran the bundle target.");
    await File.WriteAllTextAsync(asset, Svg("orange"));
    File.SetLastWriteTimeUtc(asset, removalStamp.AddDays(-1));
    await PublishAsync("CSS asset restored with an older timestamp");
    if (!PublishedCss().Contains("orange", StringComparison.Ordinal))
        throw new InvalidOperationException("Restoring a previously resolved CSS asset did not update the bundle.");

    await File.WriteAllBytesAsync(font, [119, 79, 70, 70, 1]);
    await PublishAsync("non-inline font asset edit");
    var publishedCss = PublishedCss();
    var fontUrl = System.Text.RegularExpressions.Regex.Match(publishedCss, @"url\((?<path>/assets/[^)]+\.woff)\)");
    if (!fontUrl.Success || !File.ReadAllBytes(Path.Combine(publishDirectory, "wwwroot", fontUrl.Groups["path"].Value[1..]))
        .AsSpan().SequenceEqual(new byte[] { 119, 79, 70, 70, 1 }))
        throw new InvalidOperationException("The published CSS does not load the updated font bytes.");

    var priorStamp = File.GetLastWriteTimeUtc(stamp);
    var downloads = Directory.CreateDirectory(Path.Combine(project, "downloads")).FullName;
    var publicAsset = Path.Combine(downloads, "BINARY-LICENSE");
    await File.WriteAllTextAsync(publicAsset, "new public asset");
    File.SetLastWriteTimeUtc(publicAsset, priorStamp.AddDays(-1));
    await PublishAsync("older file added to configured public directory");
    if (await File.ReadAllTextAsync(Path.Combine(publishDirectory, "wwwroot", "BINARY-LICENSE")) != "new public asset")
        throw new InvalidOperationException("The configured public directory's new file was not published.");
    var addedStamp = File.GetLastWriteTimeUtc(stamp);
    await PublishAsync("unchanged after public asset addition");
    if (File.GetLastWriteTimeUtc(stamp) != addedStamp)
        throw new InvalidOperationException("An unchanged publish reran the bundle target after public asset addition.");
    var firstAsset = Path.Combine(project, "initially-missing.svg");
    await File.WriteAllTextAsync(firstAsset, Svg("purple"));
    File.SetLastWriteTimeUtc(firstAsset, addedStamp.AddDays(-1));
    var cards = Directory.CreateDirectory(Path.Combine(project, "cards")).FullName;
    var card = Path.Combine(cards, "first.payload");
    await File.WriteAllTextAsync(card, "new payload from import glob");
    File.SetLastWriteTimeUtc(card, addedStamp.AddDays(-1));
    await PublishAsync("first CSS asset and glob match with older timestamps");
    RequirePublished("new payload from import glob");
    if (!PublishedCss().Contains("purple", StringComparison.Ordinal))
        throw new InvalidOperationException("Adding a previously unresolved CSS asset did not update the bundle.");

    static string Svg(string color) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" width="1" height="1"><rect width="1" height="1" fill="{color}"/></svg>""";

    string PublishedCss()
    {
        var publicRoot = Path.Combine(publishDirectory, "wwwroot");
        var index = File.ReadAllText(Path.Combine(publicRoot, "index.html"));
        var style = System.Text.RegularExpressions.Regex.Match(index, "href=\"(?<path>[^\"]+\\.css)\"");
        return File.ReadAllText(Path.Combine(publicRoot, style.Groups["path"].Value.TrimStart('/')));
    }

    async Task PublishAsync(string scenario)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = project };
        foreach (var argument in new[] { "publish", "-c", "Release", "-o", publishDirectory, $"-p:_JoltHost={host}" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet publish.");
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Publish failed for {scenario} with exit code {process.ExitCode}.");
        Console.WriteLine($"Published {scenario}.");
    }

    void RequirePublished(string expected)
    {
        var publicRoot = Path.Combine(publishDirectory, "wwwroot");
        var index = File.ReadAllText(Path.Combine(publicRoot, "index.html"));
        var script = System.Text.RegularExpressions.Regex.Match(index, "src=\"(?<path>[^\"]+\\.js)\"");
        if (!script.Success || !File.ReadAllText(Path.Combine(publicRoot, script.Groups["path"].Value.TrimStart('/')))
            .Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"The published index does not load a bundle containing '{expected}'.");
    }
}
finally
{
    Directory.Delete(scratch, recursive: true);
}

static string GetScriptPath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
