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

    private HelperProcess(Process process) => _process = process;

    public static HelperProcess Start(params string[] arguments)
    {
        var directory = AppContext.BaseDirectory;
        var exe = Path.Combine(directory, "ServicesChecker.TestHelper.exe");
        var info = File.Exists(exe)
            ? new ProcessStartInfo(exe)
            : new ProcessStartInfo("dotnet") { ArgumentList = { Path.Combine(directory, "ServicesChecker.TestHelper.dll") } };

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
        return new HelperProcess(process);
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
        _process.Dispose();
    }
}
