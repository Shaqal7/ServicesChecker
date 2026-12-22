using System.ComponentModel;
using System.Diagnostics;

namespace ServicesChecker.Infrastructure.Services;

/// <summary>A snapshot of a running process; <see cref="ExecutablePath"/> is null when it cannot be read.</summary>
public sealed record RunningProcess(int Id, string Name, string? ExecutablePath)
{
    /// <summary>
    /// Processes of the executable with the given name (without extension) currently running on this machine.
    /// A process that cannot be inspected (another account, elevated, protected) is listed without a path; it is
    /// left out only when its id is no longer in the process list.
    /// </summary>
    public static IReadOnlyList<RunningProcess> FindByName(string processName)
    {
        var result = new List<RunningProcess>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                // Process.HasExited is not used: for a process of another account it throws on one runtime
                // and reports true on another, which would silently skip a live process.
                if (Inspect(process.Id, process.ProcessName, () => process.MainModule?.FileName, IsRunning) is { } running)
                    result.Add(running);
            }
        }

        return result;
    }

    /// <summary>
    /// Snapshot of one process: its path when <paramref name="readPath"/> succeeds; otherwise no path, or null
    /// when <paramref name="isRunning"/> says the id is gone (the process exited while it was being inspected).
    /// </summary>
    internal static RunningProcess? Inspect(int id, string name, Func<string?> readPath, Func<int, bool> isRunning)
    {
        try
        {
            return new RunningProcess(id, name, readPath());
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return isRunning(id) ? new RunningProcess(id, name, null) : null;
        }
    }

    /// <summary>False only when no process with the id exists; any doubt counts as running.</summary>
    private static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }
}
