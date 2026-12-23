using Avalonia;
using System;
using System.Runtime.CompilerServices;
using ServicesChecker.Mcp;

namespace ServicesChecker.UI;

sealed class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "--mcp": an MCP server over the standard handles instead of the window. Avalonia is not initialised
        // (not even loaded: the GUI path is a separate method).
        if (McpServerHost.IsMcpMode(args))
            return McpServerHost.Run(args);

        return RunGui(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunGui(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
