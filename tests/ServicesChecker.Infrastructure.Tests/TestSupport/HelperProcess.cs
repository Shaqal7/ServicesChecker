using System.Diagnostics;

namespace ServicesChecker.Infrastructure.Tests.TestSupport;

/// <summary>
/// A running <c>ServicesChecker.TestHelper</c> process: a second ServicesChecker process for tests of
/// locks, shared state and the operation log. Killed on dispose if it is still running.
/// </summary>
public sealed class HelperProcess : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);
    private readonly Process _process;
    private readonly string? _copy;

    private HelperProcess(Process process, string? copy = null)
    {
        _process = process;
        _copy = copy;
    }

    /// <summary>Full path of the helper executable next to the test assembly.</summary>
    public static string ExecutablePath => Path.Combine(AppContext.BaseDirectory, "ServicesChecker.TestHelper.exe");

    public int Id => _process.Id;

    public bool HasExited => _process.HasExited;

    public static HelperProcess Start(params string[] arguments)
    {
        var directory = AppContext.BaseDirectory;
        var exe = ExecutablePath;
        var info = File.Exists(exe)
            ? new ProcessStartInfo(exe)
            : new ProcessStartInfo("dotnet") { ArgumentList = { Path.Combine(directory, "ServicesChecker.TestHelper.dll") } };
        return Start(info, arguments, copy: null);
    }

    /// <summary>
    /// Starts a copy of the helper executable named <paramref name="processName"/>.exe (next to the original, so it
    /// finds its assembly): a process with a name no other process has, safe to kill by name. The copy is deleted on dispose.
    /// </summary>
    public static HelperProcess StartNamed(string processName, params string[] arguments)
    {
        var copy = Path.Combine(AppContext.BaseDirectory, processName + ".exe");
        File.Copy(ExecutablePath, copy, overwrite: true);
        return Start(new ProcessStartInfo(copy), arguments, copy);
    }

    /// <summary>
    /// Starts a copy of the helper named <paramref name="processName"/>.exe in <paramref name="directory"/>, with the
    /// files it needs: a program that runs from an installation folder. The copy of the executable is deleted on dispose.
    /// </summary>
    public static HelperProcess StartIn(string directory, string processName, params string[] arguments)
    {
        Directory.CreateDirectory(directory);
        const string helper = "ServicesChecker.TestHelper";
        foreach (var file in new[]
                 {
                     helper + ".dll", helper + ".runtimeconfig.json", "ServicesChecker.Infrastructure.dll",
                     "ServicesChecker.Application.dll", "ServicesChecker.Domain.dll"
                 })
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(directory, file), overwrite: true);

        var copy = Path.Combine(directory, processName + ".exe");
        File.Copy(ExecutablePath, copy, overwrite: true);
        return Start(new ProcessStartInfo(copy), arguments, copy);
    }

    private static HelperProcess Start(ProcessStartInfo info, string[] arguments, string? copy)
    {
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;

        var process = Process.Start(info) ?? throw new InvalidOperationException("the helper process did not start");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        return new HelperProcess(process, copy);
    }

    /// <summary>Next line of the helper's standard output; fails the test after the timeout.</summary>
    public async Task<string> ReadLineAsync(TimeSpan? timeout = null)
    {
        var line = await _process.StandardOutput.ReadLineAsync().WaitAsync(timeout ?? DefaultTimeout);
        return line ?? throw new InvalidOperationException($"the helper process ended (exit code {ExitCodeOrNull()})");
    }

    public void SendLine(string line = "")
    {
        _process.StandardInput.WriteLine(line);
        _process.StandardInput.Flush();
    }

    public async Task WaitForExitAsync(TimeSpan? timeout = null) =>
        await _process.WaitForExitAsync().WaitAsync(timeout ?? DefaultTimeout);

    /// <summary>Kills the helper the way a crash would: no cleanup code runs.</summary>
    public async Task KillAsync()
    {
        _process.Kill(entireProcessTree: true);
        await WaitForExitAsync();
    }

    private int? ExitCodeOrNull() => _process.HasExited ? _process.ExitCode : null;

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // already gone
        }

        if (_copy is not null)
        {
            try
            {
                _process.WaitForExit(10_000);
            }
            catch (InvalidOperationException)
            {
                // never started
            }
        }
        _process.Dispose();

        for (var attempt = 0; _copy is not null && attempt < 20 && File.Exists(_copy); attempt++)
        {
            try
            {
                File.Delete(_copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }
}
