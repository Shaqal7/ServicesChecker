using Microsoft.Extensions.Hosting;

namespace ServicesChecker.Mcp;

/// <summary>
/// Keeps the process alive until running tool calls finish. The MCP server stops the host when the client closes
/// standard input; this service then refuses new calls and waits for the running ones (a deployment must not be
/// cut short), ignoring the stop timeout on purpose.
/// </summary>
internal sealed class McpShutdownService(McpCallTracker tracker, IHostApplicationLifetime lifetime) : IHostedService
{
    private CancellationTokenRegistration _stopping;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopping = lifetime.ApplicationStopping.Register(tracker.BeginShutdown);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        tracker.BeginShutdown();
        await tracker.WaitForIdleAsync();
        await _stopping.DisposeAsync();
    }
}
