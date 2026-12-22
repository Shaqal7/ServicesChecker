using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using ServicesChecker.Mcp.Tests.TestSupport;

namespace ServicesChecker.Mcp.Tests.Integration;

/// <summary>
/// A copy of the built application (<c>ServicesChecker.exe</c> of the UI project) in a temporary directory, with
/// its own configuration files next to the executable, as the application reads them from its own directory.
/// Also holds folders for sources, the working folder and installations.
/// </summary>
internal sealed class McpApplication : IDisposable
{
    private static readonly JsonSerializerOptions ConfigJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public McpApplication()
    {
        Directory.CreateDirectory(AppDirectory);
        CopyApplication(UiOutputDirectory, AppDirectory);
    }

    public TempDirectory Root { get; } = new();

    public string AppDirectory => Root.Combine("app");

    public string ExecutablePath => Path.Combine(AppDirectory, "ServicesChecker.exe");

    /// <summary>The post-deploy command of the tests: the helper executable copied next to the test assembly.</summary>
    public static string HelperExecutablePath => Path.Combine(AppContext.BaseDirectory, "ServicesChecker.TestHelper.exe");

    private static string UiOutputDirectory =>
        typeof(McpApplication).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "UiOutputDirectory").Value!;

    public string Folder(string relativePath)
    {
        var path = Root.Combine(relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    public void WriteConfig(string fileName, object content) =>
        File.WriteAllText(Path.Combine(AppDirectory, fileName), JsonSerializer.Serialize(content, ConfigJson));

    public RawMcpSession StartSession(IReadOnlyDictionary<string, string>? environment = null) =>
        RawMcpSession.Start(ExecutablePath, Root.Path, environment);

    public void Dispose() => Root.Dispose();

    /// <summary>
    /// Copies the top-level files and the Windows runtime folders of the build output: enough to run, without the
    /// native libraries of other platforms.
    /// </summary>
    private static void CopyApplication(string source, string target)
    {
        if (!File.Exists(Path.Combine(source, "ServicesChecker.exe")))
            throw new InvalidOperationException($"ServicesChecker.exe is not built in {source}");

        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));

        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        foreach (var runtime in new[] { "win", "win-" + architecture })
        {
            var from = Path.Combine(source, "runtimes", runtime);
            if (!Directory.Exists(from))
                continue;

            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(target, "runtimes", runtime, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }
    }
}
