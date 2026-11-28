using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jazor.EmitTest;

internal static class BrowserSmokeTestHelper
{
    public static async Task<BrowserSmokeProcessResult> RunBrowserDumpDomAsync(
        string browserPath,
        string indexPath,
        int virtualTimeBudgetMilliseconds = 5000)
    {
        var harnessRoot = Path.GetDirectoryName(indexPath)!;
        return await RunBrowserDumpDomAsync(
            browserPath,
            new Uri(Path.GetFullPath(indexPath)),
            harnessRoot,
            virtualTimeBudgetMilliseconds);
    }

    public static async Task<BrowserSmokeProcessResult> RunBrowserDumpDomAsync(
        string browserPath,
        Uri pageUri,
        string workingDirectory,
        int virtualTimeBudgetMilliseconds = 5000)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(browserPath);
        ArgumentNullException.ThrowIfNull(pageUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        var userDataRoot = Path.Combine(workingDirectory, ".browser-profile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(userDataRoot);

        try
        {
            return await RunProcessAsync(
                browserPath,
                workingDirectory,
                [
                    "--headless=new",
                    "--disable-gpu",
                    "--disable-dev-shm-usage",
                    "--no-first-run",
                    "--no-default-browser-check",
                    "--no-sandbox",
                    "--allow-file-access-from-files",
                    "--run-all-compositor-stages-before-draw",
                    $"--virtual-time-budget={virtualTimeBudgetMilliseconds}",
                    "--dump-dom",
                    $"--user-data-dir={userDataRoot}",
                    pageUri.AbsoluteUri
                ],
                TimeSpan.FromSeconds(45));
        }
        finally
        {
            try
            {
                if (Directory.Exists(userDataRoot))
                    Directory.Delete(userDataRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    public static async Task<BrowserSmokeProcessResult> RunBrowserDumpDomFromHttpAsync(
        string browserPath,
        string indexPath,
        int virtualTimeBudgetMilliseconds = 5000)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexPath);

        var root = Path.GetDirectoryName(Path.GetFullPath(indexPath))
            ?? throw new ArgumentException("The browser harness index path has no parent directory.", nameof(indexPath));
        await using var server = await StaticFileServer.StartAsync(root);
        var relativeIndex = Path.GetRelativePath(root, indexPath).Replace(Path.DirectorySeparatorChar, '/');
        var pageUri = new Uri(server.BaseUri, relativeIndex);
        return await RunBrowserDumpDomAsync(browserPath, pageUri, root, virtualTimeBudgetMilliseconds);
    }

    public static string? ResolveBrowserExecutable()
    {
        var explicitPath = Environment.GetEnvironmentVariable("JAZOR_BROWSER_EXE")?.Trim();
        if (string.IsNullOrWhiteSpace(explicitPath))
            explicitPath = Environment.GetEnvironmentVariable("JAZOR_BROWSER_PATH")?.Trim();

        if (!string.IsNullOrWhiteSpace(explicitPath))
            return ResolveBrowserPath(explicitPath);

        // Chrome 必须排在 Edge 之前：Edge 在 Windows 上会自我重启，被 spawn 的启动器 PID 立即退出，
        // 调用方 kill 不到真实浏览器进程，残留进程会锁住临时 profile 目录导致清理失败。
        var candidates = OperatingSystem.IsWindows()
            ? new[]
            {
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"),
                "chrome.exe"
            }
            : OperatingSystem.IsMacOS()
                ? new[]
                {
                    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                    "google-chrome",
                    "chromium"
                }
                : new[]
                {
                    "google-chrome",
                    "google-chrome-stable",
                    "chromium",
                    "chromium-browser"
                };

        foreach (var candidate in candidates)
        {
            var resolved = TryResolveBrowserExecutable(candidate);
            if (resolved is not null)
                return resolved;
        }

        return null;
    }

    public static JsonDocument ReadBrowserSmokePayload(BrowserSmokeProcessResult browser, string markerDescription)
    {
        var match = Regex.Match(
            browser.StandardOutput,
            "data-jazor-smoke=\"(?<payload>[A-Za-z0-9+/=]+)\"",
            RegexOptions.CultureInvariant);
        Assert.IsTrue(
            match.Success,
            $"Browser DOM did not contain the {markerDescription} smoke result marker." + Environment.NewLine + browser);

        var json = Encoding.UTF8.GetString(Convert.FromBase64String(match.Groups["payload"].Value));
        return JsonDocument.Parse(json);
    }

    private static async Task<BrowserSmokeProcessResult> RunProcessAsync(
        string fileName,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        RepositoryTemp.ApplyProcessEnvironment(startInfo);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();

        var timedOut = false;
        using var timeoutSource = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            await process.WaitForExitAsync();
        }

        var output = await standardOutput;
        var error = await standardError;
        return timedOut
            ? new BrowserSmokeProcessResult(-1, output, $"Process timed out after {timeout}." + Environment.NewLine + error)
            : new BrowserSmokeProcessResult(process.ExitCode, output, error);
    }

    private static string? TryResolveBrowserExecutable(string candidate)
    {
        if (candidate.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            candidate.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal) ||
            candidate.Contains(':', StringComparison.Ordinal))
        {
            return ResolveBrowserPath(candidate);
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT")
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];

        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            foreach (var extension in extensions)
            {
                var fileName = candidate.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                    ? candidate
                    : candidate + extension;
                var fullPath = Path.Combine(directory, fileName);
                if (ResolveBrowserPath(fullPath) is { } resolved)
                    return resolved;
            }
        }

        return null;
    }

    private static string? ResolveBrowserPath(string path)
    {
        var browser = new FileInfo(path);
        if (!browser.Exists)
            return null;

        // Linux Chrome's launcher locates its adjacent binary from $0. Pass the installed
        // launcher path so /usr/bin aliases cannot affect resolution from the fixture cwd.
        return OperatingSystem.IsLinux()
            ? browser.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? browser.FullName
            : browser.FullName;
    }

    private sealed class StaticFileServer : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private StaticFileServer(WebApplication app, Uri baseUri)
        {
            _app = app;
            BaseUri = baseUri;
        }

        public Uri BaseUri { get; }

        public static async Task<StaticFileServer> StartAsync(string root)
        {
            var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var app = builder.Build();
            app.Run(context => HandleAsync(context, normalizedRoot));
            await app.StartAsync();

            var addresses = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()?.Addresses;
            var address = addresses?.SingleOrDefault()
                ?? throw new InvalidOperationException("Kestrel did not report the browser smoke server address.");
            return new StaticFileServer(app, new Uri(address, UriKind.Absolute));
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _app.StopAsync();
            }
            finally
            {
                await _app.DisposeAsync();
            }
        }

        private static async Task HandleAsync(HttpContext context, string root)
        {
            try
            {
                var requestPath = Uri.UnescapeDataString(context.Request.Path.Value ?? "/");
                var relativePath = requestPath == "/" ? "index.html" : requestPath.TrimStart('/');
                if (relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .Any(static segment => segment is "." or ".."))
                {
                    context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                    return;
                }

                var filePath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!filePath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
                {
                    context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                    return;
                }

                var bytes = await File.ReadAllBytesAsync(filePath);
                context.Response.StatusCode = (int)HttpStatusCode.OK;
                context.Response.ContentType = ContentType(Path.GetExtension(filePath));
                context.Response.ContentLength = bytes.Length;
                if (!HttpMethods.IsHead(context.Request.Method))
                    await context.Response.Body.WriteAsync(bytes);
            }
            catch
            {
                if (!context.Response.HasStarted)
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            }
        }

        private static string ContentType(string extension)
            => extension.ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".js" or ".mjs" => "text/javascript; charset=utf-8",
                ".json" or ".map" => "application/json; charset=utf-8",
                ".svg" => "image/svg+xml",
                _ => "application/octet-stream"
            };
    }
}

internal sealed record BrowserSmokeProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public override string ToString()
        => $"ExitCode: {ExitCode}{Environment.NewLine}STDOUT:{Environment.NewLine}{StandardOutput}{Environment.NewLine}STDERR:{Environment.NewLine}{StandardError}";
}
