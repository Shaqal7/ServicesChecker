using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Services;

public class WindowsServiceManager : IWindowsServiceManager
{
    private const int TimeoutSeconds = 30;
    private readonly ServiceProcesses _processes = new();

    public Task<ServiceStatus> GetStatusAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            try
            {
                using var service = new ServiceController(serviceName);
                return MapStatus(service.Status);
            }
            catch (InvalidOperationException)
            {
                return ServiceStatus.Error;
            }
            catch (Exception)
            {
                return ServiceStatus.Unknown;
            }
        }, cancellationToken);
    }

    public Task StartAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            using var service = new ServiceController(serviceName);
            if (service.Status != ServiceControllerStatus.Running &&
                service.Status != ServiceControllerStatus.StartPending)
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(TimeoutSeconds));
            }
        }, cancellationToken);
    }

    public Task StopAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            using var service = new ServiceController(serviceName);
            if (service.Status != ServiceControllerStatus.Stopped &&
                service.Status != ServiceControllerStatus.StopPending)
            {
                // Not waited for here, but a later TryStopAsync of the stopped service does.
                _processes.Track(serviceName, RunningDependents(serviceName));
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(TimeoutSeconds));
            }
        }, cancellationToken);
    }

    public async Task RestartAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        await StopAsync(serviceName, cancellationToken);
        await StartAsync(serviceName, cancellationToken);
    }

    public Task<string?> GetVersionAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var exePath = await GetExecutablePathAsync(serviceName, cancellationToken);
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                return "Unknown";

            try
            {
                var versionInfo = FileVersionInfo.GetVersionInfo(exePath);
                return versionInfo.FileVersion ?? versionInfo.ProductVersion ?? "Unknown";
            }
            catch
            {
                return "Unknown";
            }
        }, cancellationToken);
    }

    public Task<string?> GetExecutablePathAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
                var imagePath = key?.GetValue("ImagePath")?.ToString();

                if (string.IsNullOrEmpty(imagePath))
                    return null;

                // Remove quotes and arguments
                imagePath = imagePath.Trim('"');
                var spaceIndex = imagePath.IndexOf(' ');
                if (spaceIndex > 0 && !File.Exists(imagePath))
                {
                    imagePath = imagePath[..spaceIndex];
                }

                return imagePath;
            }
            catch
            {
                return null;
            }
        }, cancellationToken);
    }

    public Task<bool> ServiceExistsAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            try
            {
                using var service = new ServiceController(serviceName);
                // Access a property to trigger validation
                _ = service.Status;
                return true;
            }
            catch (InvalidOperationException)
            {
                // Service doesn't exist
                return false;
            }
            catch
            {
                // Other errors (e.g., access denied) - assume service exists but we can't access it
                return true;
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Opens the service with the rights to query, stop and start it, which is exactly what a deployment needs,
    /// without changing it. <see cref="ServiceController"/> has no such check, so the service control manager is
    /// asked directly.
    /// </summary>
    public Task<ServiceControlResult> CheckControlAsync(string serviceName, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(serviceName))
                return new ServiceControlResult(ServiceControlOutcome.NotFound, "the service name is empty");

            var manager = NativeMethods.OpenSCManager(null, null, NativeMethods.ScManagerConnect);
            if (manager == IntPtr.Zero)
                return FromWin32Error(Marshal.GetLastPInvokeError());
            try
            {
                var service = NativeMethods.OpenService(
                    manager, serviceName, NativeMethods.ServiceQueryStatus | NativeMethods.ServiceStart | NativeMethods.ServiceStop);
                if (service == IntPtr.Zero)
                    return FromWin32Error(Marshal.GetLastPInvokeError());
                NativeMethods.CloseServiceHandle(service);
                return ServiceControlResult.Success;
            }
            finally
            {
                NativeMethods.CloseServiceHandle(manager);
            }
        }, cancellationToken);

    public Task<ServiceControlResult> TryStopAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default) =>
        Task.Run(() => OperatingSystem.IsWindows() ? Control(serviceName, timeout, stop: true) : NotOnWindows, cancellationToken);

    public Task<ServiceControlResult> TryStartAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default) =>
        Task.Run(() => OperatingSystem.IsWindows() ? Control(serviceName, timeout, stop: false) : NotOnWindows, cancellationToken);

    private static ServiceControlResult NotOnWindows { get; } =
        new(ServiceControlOutcome.Failed, "Windows services are available only on Windows");

    [SupportedOSPlatform("windows")]
    private ServiceControlResult Control(string serviceName, TimeSpan timeout, bool stop)
    {
        var clock = Stopwatch.StartNew();
        var wanted = stop ? ServiceControllerStatus.Stopped : ServiceControllerStatus.Running;
        try
        {
            using var service = new ServiceController(serviceName);
            var status = service.Status;
            if (status == wanted)
                return stop ? WaitForProcess() : ServiceControlResult.Success;

            if (stop)
                _processes.Track(serviceName, RunningDependents(serviceName));

            // A stop or start already in progress is only waited for.
            if (stop && status != ServiceControllerStatus.StopPending)
                service.Stop();
            else if (!stop && status != ServiceControllerStatus.StartPending)
                service.Start();

            service.WaitForStatus(wanted, timeout);
            return stop ? WaitForProcess() : ServiceControlResult.Success;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            return new ServiceControlResult(ServiceControlOutcome.Timeout,
                $"the service did not reach {wanted} within {timeout.TotalSeconds:0.#} s");
        }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception win32)
        {
            return FromWin32Error(win32.NativeErrorCode, ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or ArgumentException)
        {
            return new ServiceControlResult(ServiceControlOutcome.Failed, ex.Message);
        }

        // The files of the service are free only when its process has ended, which is after Windows reports it as stopped.
        ServiceControlResult WaitForProcess() => _processes.WaitForExit(serviceName, timeout - clock.Elapsed)
            ? ServiceControlResult.Success
            : new ServiceControlResult(ServiceControlOutcome.Timeout,
                $"the service stopped, but its process or the one of a dependent service did not end within {timeout.TotalSeconds:0.#} s");
    }

    /// <summary>Names of the services that <see cref="ServiceController.Stop()"/> stops before this one, also indirect ones.</summary>
    [SupportedOSPlatform("windows")]
    private static List<string> RunningDependents(string serviceName)
    {
        // Not the controller that stops the service: it keeps the dependent ones it returned and stops them later,
        // which fails when they are disposed here.
        using var service = new ServiceController(serviceName);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Add(service);
        return [.. names];

        void Add(ServiceController parent)
        {
            foreach (var dependent in parent.DependentServices)
            {
                using (dependent)
                {
                    if (dependent.Status != ServiceControllerStatus.Stopped && names.Add(dependent.ServiceName))
                        Add(dependent);
                }
            }
        }
    }

    private static ServiceControlResult FromWin32Error(int error, string? message = null)
    {
        var text = message ?? new Win32Exception(error).Message;
        return error switch
        {
            NativeMethods.ErrorAccessDenied => new ServiceControlResult(ServiceControlOutcome.AccessDenied, text),
            NativeMethods.ErrorServiceDoesNotExist or NativeMethods.ErrorInvalidName =>
                new ServiceControlResult(ServiceControlOutcome.NotFound, text),
            _ => new ServiceControlResult(ServiceControlOutcome.Failed, text)
        };
    }

    private static class NativeMethods
    {
        public const uint ScManagerConnect = 0x0001;
        public const uint ServiceQueryStatus = 0x0004;
        public const uint ServiceStart = 0x0010;
        public const uint ServiceStop = 0x0020;
        public const int ErrorAccessDenied = 5;
        public const int ErrorInvalidName = 123;
        public const int ErrorServiceDoesNotExist = 1060;

        [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

        [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

        [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseServiceHandle(IntPtr handle);
    }

    private static ServiceStatus MapStatus(ServiceControllerStatus status)
    {
        return status switch
        {
            ServiceControllerStatus.Running => ServiceStatus.Running,
            ServiceControllerStatus.Stopped => ServiceStatus.Stopped,
            ServiceControllerStatus.StartPending => ServiceStatus.StartPending,
            ServiceControllerStatus.StopPending => ServiceStatus.StopPending,
            ServiceControllerStatus.Paused => ServiceStatus.Paused,
            ServiceControllerStatus.PausePending => ServiceStatus.Paused,
            ServiceControllerStatus.ContinuePending => ServiceStatus.StartPending,
            _ => ServiceStatus.Unknown
        };
    }
}
