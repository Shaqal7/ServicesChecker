using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ServicesChecker.Infrastructure.Services;

/// <summary>
/// The processes of services that were told to stop. Windows reports a service as stopped before its process has ended
/// and released its files, and from then on no longer tells which process it was. So the process is opened before the
/// stop; the open handle also keeps Windows from giving the process id to another process.
/// </summary>
internal sealed class ServiceProcesses
{
    private readonly Dictionary<string, List<SafeProcessHandle>> _processes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Remembers the process the service runs in, until it has ended. Does nothing when the service does not run,
    /// shares its process with other services (which may keep it running), or its process may not be opened.
    /// </summary>
    /// <param name="dependentServices">
    /// Services that Windows stops with this one: their processes are remembered for them and for this service.
    /// </param>
    public void Track(string serviceName, params IReadOnlyList<string> dependentServices)
    {
        if (OwnProcessOf(serviceName) is { } processId)
            Track([serviceName], processId);
        foreach (var dependent in dependentServices)
        {
            if (OwnProcessOf(dependent) is { } dependentId)
                Track([serviceName, dependent], dependentId);
        }
    }

    internal void Track(IReadOnlyList<string> serviceNames, int processId)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.Synchronize, false, processId);
        if (handle.IsInvalid)
        {
            Trace.WriteLine($"ServicesChecker: cannot open process {processId} of service {serviceNames[^1]}: error {Marshal.GetLastPInvokeError()}");
            handle.Dispose();
            return;
        }

        lock (_processes)
        {
            foreach (var serviceName in serviceNames)
            {
                if (!_processes.TryGetValue(serviceName, out var handles))
                    _processes[serviceName] = handles = [];
                // A handle that is no longer needed is left to its finalizer: another caller may be waiting on it.
                handles.RemoveAll(h => HasExited(h, 0));
                handles.Add(handle);
            }
        }
    }

    /// <summary>Waits for the remembered processes of the service; false when one still runs after the timeout.</summary>
    public bool WaitForExit(string serviceName, TimeSpan timeout)
    {
        List<SafeProcessHandle> handles;
        lock (_processes)
            handles = _processes.TryGetValue(serviceName, out var tracked) ? [.. tracked] : [];

        var clock = Stopwatch.StartNew();
        foreach (var handle in handles)
        {
            var left = Math.Clamp((timeout - clock.Elapsed).TotalMilliseconds, 0, int.MaxValue);
            if (!HasExited(handle, (uint)left))
                return false;
        }

        lock (_processes)
        {
            if (_processes.TryGetValue(serviceName, out var tracked) && tracked.RemoveAll(handles.Contains) > 0 && tracked.Count == 0)
                _processes.Remove(serviceName);
        }

        return true;
    }

    private static bool HasExited(SafeProcessHandle handle, uint milliseconds) =>
        NativeMethods.WaitForSingleObject(handle, milliseconds) == NativeMethods.WaitObject0;

    /// <summary>The id of the process that runs only this service; null when there is none or it cannot be read.</summary>
    private static int? OwnProcessOf(string serviceName)
    {
        var manager = NativeMethods.OpenSCManager(null, null, NativeMethods.ScManagerConnect);
        if (manager == IntPtr.Zero)
            return null;
        try
        {
            var service = NativeMethods.OpenService(manager, serviceName, NativeMethods.ServiceQueryStatus);
            if (service == IntPtr.Zero)
                return null;
            try
            {
                return NativeMethods.QueryServiceStatusEx(
                           service, NativeMethods.ScStatusProcessInfo, out var status,
                           (uint)Marshal.SizeOf<NativeMethods.ServiceStatusProcess>(), out _)
                       && (status.ServiceType & NativeMethods.ServiceWin32OwnProcess) != 0
                       && status.ProcessId != 0
                    ? (int)status.ProcessId
                    : null;
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(manager);
        }
    }

    private static class NativeMethods
    {
        public const uint ScManagerConnect = 0x0001;
        public const uint ServiceQueryStatus = 0x0004;
        public const uint ServiceWin32OwnProcess = 0x0010;
        public const int ScStatusProcessInfo = 0;
        public const uint Synchronize = 0x00100000;
        public const uint WaitObject0 = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct ServiceStatusProcess
        {
            public uint ServiceType;
            public uint CurrentState;
            public uint ControlsAccepted;
            public uint Win32ExitCode;
            public uint ServiceSpecificExitCode;
            public uint CheckPoint;
            public uint WaitHint;
            public uint ProcessId;
            public uint ServiceFlags;
        }

        [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

        [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

        [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryServiceStatusEx(
            IntPtr service, int infoLevel, out ServiceStatusProcess status, uint size, out uint bytesNeeded);

        [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);
    }
}
