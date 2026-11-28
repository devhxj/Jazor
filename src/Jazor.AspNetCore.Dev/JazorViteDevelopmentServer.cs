using Jazor.NodeHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jazor.AspNetCore.Dev;

/// <summary>Owns an embedded Vite server and its NodeApi environment.</summary>
internal sealed class JazorViteDevelopmentServer(
    IHostEnvironment environment,
    IHttpClientFactory httpClientFactory,
    IOptions<JazorSPAOptions> options,
    ILogger<JazorViteDevelopmentServer> logger) : IHostedService, IAsyncDisposable
{
    internal const string HttpClientName = "JazorSPA";
    private NodeViteServer? _server;
    private JoltDevelopmentSession? _jolt;
    private readonly JazorSPAOptions _options = options.Value;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
            return;

        var tool = _options.JoltHost is null && _options.JoltTool is null
            ? null : new JoltDevelopmentTool(_options.JoltHost, _options.JoltTool);
        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Vite.StartupTimeout);
        if (tool is null || !_options.Vite.LaunchServer)
        {
            // 普通 ES 模块宿主自启前只短暂尝试复用端口。显式附接允许外部 Vite 完成首次转换。
            using var attach = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            if (_options.Vite.LaunchServer)
                attach.CancelAfter(TimeSpan.FromSeconds(1));
            try
            {
                if (await IsReadyAsync(client, attach.Token).ConfigureAwait(false))
                {
                    logger.LogInformation("Using the existing Vite development server at {ServerOrigin}.", _options.Vite.ServerOrigin);
                    return;
                }
            }
            catch (OperationCanceledException) when (attach.IsCancellationRequested && !cancellationToken.IsCancellationRequested) { }
            if (!_options.Vite.LaunchServer)
                throw new InvalidOperationException($"The configured Vite development server is not ready at '{_options.GetReadyUri()}', and LaunchServer is disabled.");
        }

        var projectRoot = _options.ResolveProjectRoot(environment.ContentRootPath);
        if (!File.Exists(Path.Combine(projectRoot, "package.json")) ||
            !File.Exists(Path.Combine(projectRoot, _options.DevelopmentEntryRelativePath)))
            throw new InvalidOperationException($"Jazor frontend project '{projectRoot}' requires package.json and '{_options.DevelopmentEntryRelativePath}'. Build the Jazor host before starting it.");

        timeout.Token.ThrowIfCancellationRequested();
        try
        {
            // Cancellation closes and joins the environment, including an
            // unfinished startup; it cannot leave a detached listener behind.
            if (tool is null)
            {
                _server = new NodeViteServer(projectRoot);
                await _server.StartAsync(projectRoot, _options.Vite.ServerOrigin.Host,
                    _options.Vite.ServerOrigin.Port, _options.GetPublicBasePath(), timeout.Token).ConfigureAwait(false);
            }
            else
            {
                var origin = _options.Vite.ServerOrigin;
                var port = origin == JazorViteServerOptions.DefaultServerOrigin ? 0 : origin.Port;
                _jolt = JoltDevelopmentSession.Start(tool, environment.ContentRootPath, projectRoot, _options, port, timeout.Token);
                _options.OwnedServerOrigin = await _jolt.WaitForOriginAsync(timeout.Token).ConfigureAwait(false);
            }
            while (!await IsReadyAsync(client, timeout.Token).ConfigureAwait(false))
            {
                _jolt?.RequireRunning();
                await Task.Delay(100, timeout.Token).ConfigureAwait(false);
            }
            _jolt?.RequireRunning();
            logger.LogInformation("{DevelopmentServer} is ready at {ServerOrigin}.",
                tool is null ? "Embedded Vite" : "Jolt", _options.GetServerOrigin());
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        var jolt = Interlocked.Exchange(ref _jolt, null);
        if (jolt is not null)
        {
            _options.OwnedServerOrigin = null;
            await jolt.DisposeAsync().ConfigureAwait(false);
        }
        var server = Interlocked.Exchange(ref _server, null);
        if (server is not null)
        {
            using var timeout = new CancellationTokenSource(_options.Vite.ShutdownTimeout);
            await server.StopAsync(timeout.Token).ConfigureAwait(false);
        }
    }

    private async Task<bool> IsReadyAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var requests = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var entry = CheckAsync(_options.GetReadyUri(), media => !_options.IsJoltApp ||
            string.Equals(media, "text/html", StringComparison.OrdinalIgnoreCase));
        if (_options.IsJoltApp)
        {
            var script = new Uri(_options.GetServerOrigin(), _options.BuildPublicUrl("@vite/client"));
            await Task.WhenAll(entry, CheckAsync(script, static media =>
                string.Equals(media, "text/javascript", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(media, "application/javascript", StringComparison.OrdinalIgnoreCase)))
                .ConfigureAwait(false);
        }
        else
            await entry.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return !requests.IsCancellationRequested;

        async Task CheckAsync(Uri uri, Func<string?, bool> accepts)
        {
            try
            {
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, requests.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode && accepts(response.Content.Headers.ContentType?.MediaType))
                    return;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (requests.IsCancellationRequested) { return; }
            // 一个资源已确认无效时，另一项检查无须等到整个启动期限。
            await requests.CancelAsync().ConfigureAwait(false);
        }
    }
}
