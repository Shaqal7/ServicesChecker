using System.Diagnostics;
using ServicesChecker.Application.Interfaces.Services;

namespace ServicesChecker.Infrastructure.Services;

public sealed class DockerCommandRunner : IDockerCommandRunner
{
    private readonly string _fileName;
    private readonly Action<Process> _killTree;

    public DockerCommandRunner()
        : this("docker", static process => process.Kill(entireProcessTree: true))
    {
    }

    /// <summary>For tests: another executable in place of docker and another way to kill it.</summary>
    internal DockerCommandRunner(string fileName, Action<Process> killTree)
    {
        _fileName = fileName;
        _killTree = killTree;
    }

    public bool IsCommandAvailable()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
            return false;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(directory.Trim('"'), "docker.exe")))
                    return true;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry cannot contain the command.
            }
        }

        return false;
    }

    public async Task<DockerCommandResult> RunAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new DockerCommandResult(null, string.Empty);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);

        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            var text = await output;
            await error;
            return new DockerCommandResult(process.ExitCode, text);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            return new DockerCommandResult(null, string.Empty);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }
    }

    private void TryKill(Process process)
    {
        try
        {
            _killTree(process);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // Already exited, or a part of the tree could not be terminated: the command is reported as failed anyway.
            Trace.WriteLine($"ServicesChecker: cannot kill the docker process: {ex.Message}");
        }
    }
}
