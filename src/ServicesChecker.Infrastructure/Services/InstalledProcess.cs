using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ServicesChecker.Infrastructure.Services;

/// <summary>
/// A running process whose executable lies in a given folder, or may lie there: a process whose path cannot be read
/// is listed too, never skipped. The open handle keeps Windows from giving the process id to another process, so the
/// process found is the one closed later.
/// </summary>
internal sealed class InstalledProcess : IDisposable
{
    private readonly SafeProcessHandle? _handle;

    private InstalledProcess(int id, string name, SafeProcessHandle? handle)
    {
        Id = id;
        Name = name;
        _handle = handle;
    }

    public int Id { get; }

    /// <summary>The configured name, as given to <see cref="Find"/>.</summary>
    public string Name { get; }

    /// <summary>False when the path of the process cannot be read or Windows does not allow this process to end it.</summary>
    public bool CanClose => _handle is not null;

    /// <summary>True for a process that was ending already and whose folder Windows no longer tells.</summary>
    public bool IsFolderUnknown { get; private init; }

    /// <summary>Whether the process has ended and released its files; false for one that cannot be opened.</summary>
    public bool HasExited => _handle is not null && NativeMethods.WaitForSingleObject(_handle, 0) == NativeMethods.WaitObject0;

    /// <summary>
    /// The running processes with one of the names (with or without <c>.exe</c>) and an executable in
    /// <paramref name="directory"/> or below it, without the current process.
    /// </summary>
    public static List<InstalledProcess> Find(IEnumerable<string> names, string directory)
    {
        var folders = new[] { Path.GetFullPath(directory), CanonicalPath(directory) };
        var found = new List<InstalledProcess>();
        try
        {
            foreach (var name in names.DistinctBy(ProcessNameOf, StringComparer.OrdinalIgnoreCase))
            {
                var processName = ProcessNameOf(name);
                if (processName.Length == 0)
                    continue;
                var opened = new List<InstalledProcess>();
                foreach (var id in IdsOf(processName))
                {
                    if (id != Environment.ProcessId && Open(id, name, folders) is { } installed)
                    {
                        found.Add(installed);
                        opened.Add(installed);
                    }
                }

                if (opened.Count == 0)
                    continue;

                // An id may have passed to another program before it was opened; the open handles rule that out now.
                var current = IdsOf(processName);
                foreach (var gone in opened.Where(p => !current.Contains(p.Id)))
                {
                    found.Remove(gone);
                    gone.Dispose();
                }
            }

            return found;
        }
        catch
        {
            found.ForEach(p => p.Dispose());
            throw;
        }
    }

    /// <summary>The name Windows lists the process under: without surrounding spaces and <c>.exe</c>.</summary>
    public static string ProcessNameOf(string configured)
    {
        var name = configured.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>
    /// Asks the main window to close. False when there is no window to ask: a program without one, in another session,
    /// or with its main window blocked by an open dialog.
    /// </summary>
    public bool AskToClose()
    {
        try
        {
            using var process = Process.GetProcessById(Id);
            return process.CloseMainWindow();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Tells the process, but not its children, to end; <see cref="HasExited"/> says when it has. False when Windows
    /// refused, also because the process is ending already.
    /// </summary>
    public bool Kill()
    {
        if (_handle is null)
            return false;
        if (NativeMethods.TerminateProcess(_handle, 1))
            return true;
        Trace.WriteLine($"ServicesChecker: cannot kill process {Name} ({Id}): {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
        return false;
    }

    public void Dispose() => _handle?.Dispose();

    private static HashSet<int> IdsOf(string processName)
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
                ids.Add(process.Id);
        }

        return ids;
    }

    /// <summary>
    /// The process when it runs from one of the folders or cannot be inspected; null when it does not or is gone. One
    /// that is ending still holds its files, so it is returned too, with a handle that is enough to wait for it.
    /// </summary>
    private static InstalledProcess? Open(int id, string name, string[] folders)
    {
        // These rights are granted for an elevated process of the same user too, unlike the ones Process.MainModule needs:
        // a program elevated in another folder is recognised, and left alone, without administrator rights.
        const uint inspect = NativeMethods.QueryLimitedInformation | NativeMethods.Synchronize;
        var query = NativeMethods.OpenProcess(inspect, false, id);
        if (query.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            query.Dispose();
            return error == NativeMethods.ErrorInvalidParameter
                ? null // no process with this id any more
                : new InstalledProcess(id, name, null);
        }

        var path = PathOf(query);
        if (path is not null && !folders.Any(f => IsUnder(path, f)) && !folders.Any(f => IsUnder(CanonicalPath(path), f)))
        {
            query.Dispose();
            return null;
        }

        if (path is not null)
        {
            var handle = NativeMethods.OpenProcess(inspect | NativeMethods.Terminate, false, id);
            if (!handle.IsInvalid)
            {
                query.Dispose();
                return new InstalledProcess(id, name, handle);
            }

            handle.Dispose();
        }

        // Windows may refuse either for a process that is ending: that is no lack of rights.
        if (IsEnding(query))
            return new InstalledProcess(id, name, query) { IsFolderUnknown = path is null };
        query.Dispose();
        return new InstalledProcess(id, name, null);
    }

    /// <summary>Whether the process has its exit code. It releases its files later, when its handle is signaled.</summary>
    private static bool IsEnding(SafeProcessHandle query) =>
        NativeMethods.GetExitCodeProcess(query, out var exitCode) && exitCode != NativeMethods.StillActive;

    private static string? PathOf(SafeProcessHandle query)
    {
        var buffer = new char[NativeMethods.MaxPathLength];
        var length = buffer.Length;
        return NativeMethods.QueryFullProcessImageName(query, 0, buffer, ref length) ? new string(buffer, 0, length) : null;
    }

    private static bool IsUnder(string path, string folder)
    {
        var prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The path with junctions, symbolic links, substituted drives and short names resolved, the way Windows reports
    /// the path of a process; the full path when it cannot be resolved.
    /// </summary>
    private static string CanonicalPath(string path)
    {
        using var handle = NativeMethods.CreateFile(
            path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, NativeMethods.BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            return Path.GetFullPath(path);

        var buffer = new char[NativeMethods.MaxPathLength];
        var length = NativeMethods.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length)
            return Path.GetFullPath(path);

        var resolved = new string(buffer, 0, (int)length);
        const string uncPrefix = @"\\?\UNC\";
        const string localPrefix = @"\\?\";
        if (resolved.StartsWith(uncPrefix, StringComparison.OrdinalIgnoreCase))
            return @"\\" + resolved[uncPrefix.Length..];
        return resolved.StartsWith(localPrefix, StringComparison.Ordinal) ? resolved[localPrefix.Length..] : resolved;
    }

    private static class NativeMethods
    {
        public const uint Terminate = 0x0001;
        public const uint QueryLimitedInformation = 0x1000;
        public const uint Synchronize = 0x00100000;
        public const uint BackupSemantics = 0x02000000;
        public const uint WaitObject0 = 0;
        public const uint StillActive = 259;
        public const int ErrorInvalidParameter = 87;
        public const int MaxPathLength = 32768;

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] path, ref int length);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(
            string path, uint desiredAccess, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
    }
}
