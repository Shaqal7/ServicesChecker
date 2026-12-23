using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ServicesChecker.Infrastructure.DependencyInjection;

namespace ServicesChecker.Mcp;

public static class McpServiceCollectionExtensions
{
    /// <summary>
    /// Registers the infrastructure shared with the GUI (<c>AddInfrastructure</c>), the seven tools and the call
    /// tracking that lets a running call finish before the process exits. The caller adds the transport.
    /// </summary>
    public static IMcpServerBuilder AddServicesCheckerMcp(this IServiceCollection services)
    {
        services.AddInfrastructure();

        services.AddSingleton(new McpToolOptions());
        services.AddSingleton<McpCallTracker>();
        services.AddSingleton<McpToolService>();

        // Registered before the transport the caller adds (it brings the hosted service that runs the MCP server):
        // hosted services stop in reverse order, so this one waits last.
        services.AddHostedService<McpShutdownService>();

        return services
            .AddMcpServer(options => options.ServerInfo = new Implementation
            {
                Name = McpServerHost.ServerName,
                Version = McpServerHost.ApplicationVersion()
            })
            .WithTools<ServicesCheckerTools>();
    }
}
