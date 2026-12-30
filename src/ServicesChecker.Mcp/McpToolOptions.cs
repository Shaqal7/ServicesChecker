namespace ServicesChecker.Mcp;

public sealed class McpToolOptions
{
    /// <summary>How long <c>start_service</c> / <c>stop_service</c> wait for the service to reach the requested state (a stopped one: also for its process to end).</summary>
    public TimeSpan ServiceControlTimeout { get; set; } = TimeSpan.FromSeconds(120);
}
