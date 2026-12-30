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
    public InstalledTestService(string directory, TimeSpan linger)
    {
        Name = $"sc-test-{Guid.NewGuid():N}"[..24];
        HeldFile = Path.Combine(directory, Name + ".held");
        var milliseconds = ((int)linger.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        ServiceControl("create", Name, "binPath=",
            $"\"{HelperProcess.ExecutablePath}\" service \"{directory}\" \"{HeldFile}\" {milliseconds}", "start=", "demand");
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
        ServiceControl("delete", Name);
    }

    private static void ServiceControl(params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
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
            throw new InvalidOperationException($"sc.exe {arguments[0]} failed ({process.ExitCode}): {output}");
    }
}
