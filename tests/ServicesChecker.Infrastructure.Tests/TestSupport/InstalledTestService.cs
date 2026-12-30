using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;

namespace ServicesChecker.Infrastructure.Tests.TestSupport;

/// <summary>
/// A test that installs a real Windows service. It runs only on the CI machine: it needs administrator rights and must
/// not add services to a developer's computer.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class InstalledServiceFactAttribute : FactAttribute
{
    public InstalledServiceFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" || !IsAdministrator())
            Skip = "Installs a Windows service: runs only on the CI machine";
    }

    private static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

/// <summary>
/// The test helper installed as a Windows service under a unique name. Its process holds <see cref="HeldFile"/> open
/// and ends only some time after the service has stopped. Removed on dispose.
/// </summary>
public sealed class InstalledTestService : IDisposable
{
    /// <param name="asNetworkService">Runs as the network service account instead of the local system.</param>
    /// <param name="dependsOn">Name of a service this one needs: stopping that one stops this one first.</param>
    public InstalledTestService(string directory, TimeSpan linger, bool asNetworkService = false, string? dependsOn = null)
    {
        Name = $"sc-test-{Guid.NewGuid():N}"[..24];
        HeldFile = Path.Combine(directory, Name + ".held");
        var milliseconds = ((int)linger.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        List<string> arguments =
        [
            "create", Name, "binPath=",
            $"\"{HelperProcess.ExecutablePath}\" service \"{directory}\" \"{HeldFile}\" {milliseconds}", "start=", "demand"
        ];
        if (asNetworkService)
        {
            // S-1-5-20 is the network service: it has to create its files in the directory.
            Run("icacls.exe", directory, "/grant", "*S-1-5-20:(OI)(CI)M");
            arguments.AddRange(["obj=", @"NT AUTHORITY\NetworkService"]);
        }

        if (dependsOn is not null)
            arguments.AddRange(["depend=", dependsOn]);
        Run("sc.exe", [.. arguments]);
    }

    public string Name { get; }

    public string HeldFile { get; }

    public bool IsFileHeld
    {
        get
        {
            try
            {
                using var file = new FileStream(HeldFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return false;
            }
            catch (IOException)
            {
                return true;
            }
        }
    }

    public void KillProcess()
    {
        if (!File.Exists(HeldFile + ".pid"))
            return;
        try
        {
            using var process = Process.GetProcessById(int.Parse(File.ReadAllText(HeldFile + ".pid"), CultureInfo.InvariantCulture));
            if (process.ProcessName != Path.GetFileNameWithoutExtension(HelperProcess.ExecutablePath))
                return;
            process.Kill();
            process.WaitForExit(30_000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // already gone
        }
    }

    public void Dispose()
    {
        KillProcess();
        Run("sc.exe", "delete", Name);
    }

    private static void Run(string tool, params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool))
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{tool} {arguments[0]} failed ({process.ExitCode}): {output}");
    }
}
