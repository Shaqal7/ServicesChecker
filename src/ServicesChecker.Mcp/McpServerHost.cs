using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace ServicesChecker.Mcp;

/// <summary>
/// Entry point of <c>ServicesChecker.exe --mcp</c>: an MCP server over standard input and output, started before
/// (and instead of) the Avalonia application.
/// <para>
/// Standard output belongs to the protocol only: the host logs to standard error, <see cref="Console.Out"/> is
/// pointed at standard error for the whole process (the transport writes to the raw output stream), and child
/// processes never inherit the standard handles (<c>IProcessRunner</c>).
/// </para>
/// </summary>
public static class McpServerHost
{
    public const string Argument = "--mcp";

    public const string ServerName = "servicechecker";

    public static bool IsMcpMode(IReadOnlyList<string> args) =>
        args.Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>The application version reported to clients: the informational version without build metadata (<c>+sha</c>).</summary>
    public static string ServerVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
            return "dev";

        var plus = informationalVersion.IndexOf('+');
        return plus > 0 ? informationalVersion[..plus] : informationalVersion;
    }

    /// <summary>Runs the server until the client closes standard input; returns the process exit code.</summary>
    public static int Run(string[] args)
    {
        try
        {
            RunAsync(args).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ServicesChecker MCP server failed: {ex}");
            return 1;
        }
    }

    private static async Task RunAsync(string[] args)
    {
        // Anything written with Console.Write by mistake goes to standard error instead of corrupting the protocol.
        Console.SetOut(Console.Error);

        using var host = CreateBuilder(args).Build();
        await host.RunAsync();
    }

    /// <summary>The host of the server: logging to standard error, the tools and the stdio transport.</summary>
    internal static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddSimpleConsole(o => o.ColorBehavior = LoggerColorBehavior.Disabled);
        builder.Services.Configure<ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Services.Configure<ConsoleLifetimeOptions>(o => o.SuppressStatusMessages = true);

        // A running tool call always finishes before the process exits (McpShutdownService waits for it).
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = Timeout.InfiniteTimeSpan);

        builder.Services.AddServicesCheckerMcp().WithStdioServerTransport();
        return builder;
    }

    internal static string ApplicationVersion() =>
        ServerVersion((Assembly.GetEntryAssembly() ?? typeof(McpServerHost).Assembly)
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
}
