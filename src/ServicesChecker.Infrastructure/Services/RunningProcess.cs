using System.Diagnostics;

namespace ServicesChecker.Infrastructure.Services;

/// <summary>A snapshot of a running process; <see cref="ExecutablePath"/> is null when it cannot be read.</summary>
public sealed record RunningProcess(int Id, string Name, string? ExecutablePath)
{
    /// <summary>Processes of the executable with the given name (without extension) currently running on this machine.</summary>
    public static IReadOnlyList<RunningProcess> FindByName(string processName)
    {
        var result = new List<RunningProcess>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try
                {
                    if (process.HasExited)
                        continue;

                    string? path = null;
                    try
                    {
                        path = process.MainModule?.FileName;
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                        // Elevated or otherwise inaccessible process: the path stays unknown.
                    }

                    result.Add(new RunningProcess(process.Id, process.ProcessName, path));
                }
                catch (InvalidOperationException)
                {
                    // The process exited while it was being inspected.
                }
            }
        }

        return result;
    }
}
