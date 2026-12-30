using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Infrastructure.Operations;

namespace ServicesChecker.Infrastructure.Services;

/// <summary>
/// Real processes for deployments. Every started process gets redirected standard input (closed right after
/// the start), output and error, so it never touches the standard handles of this process (the protocol pipes
/// of the <c>--mcp</c> server). Output is decoded as UTF-8 with replacement characters for invalid bytes, so an
/// unexpected code page never breaks the read. Nothing is written to standard output.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExitPollInterval = TimeSpan.FromMilliseconds(100);

    // After the process exits, its output pipes may stay open in a grandchild that inherited them; do not wait for it.
    private static readonly TimeSpan OutputDrainWait = TimeSpan.FromSeconds(2);

    private static readonly Encoding TolerantUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    public async Task<int> KillByNameAsync(string processName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(processName);
        var name = InstalledProcess.ProcessNameOf(processName);
        if (name.Length == 0)
            return 0;

        var killed = 0;
        var processes = Process.GetProcessesByName(name);
        try
        {
            foreach (var process in processes)
            {
                if (process.Id == Environment.ProcessId)
                    continue;
                try
                {
                    // Only the named process: its children have other names and are not on the kill list.
                    process.Kill();
                    await process.WaitForExitAsync(cancellationToken).WaitAsync(ExitWait, cancellationToken);
                    killed++;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException or TimeoutException)
                {
                    // Gone already, no rights, or still exiting: the caller checks the service again anyway.
                    Trace.WriteLine($"ServicesChecker: cannot kill process {name} ({process.Id}): {ex.Message}");
                }
            }
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }

        return killed;
    }

    public IReadOnlyList<string> FindUnclosable(IReadOnlyList<string> processNames, string directory)
    {
        ArgumentNullException.ThrowIfNull(processNames);
        ArgumentNullException.ThrowIfNull(directory);
        var processes = InstalledProcess.Find(processNames, directory);
        try
        {
            return Unclosable(processes);
        }
        finally
        {
            processes.ForEach(p => p.Dispose());
        }
    }

    public async Task<ProcessCloseResult> CloseAsync(
        IReadOnlyList<string> processNames, string directory, TimeSpan closeTimeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(processNames);
        ArgumentNullException.ThrowIfNull(directory);
        int closed, killed;
        List<string> notEnded;
        var processes = InstalledProcess.Find(processNames, directory);
        try
        {
            if (Unclosable(processes) is { Count: > 0 } denied)
                return new ProcessCloseResult(0, 0, denied, []);

            // Every process gets the time, also one without a window: it may end together with one that has a window.
            var asked = processes.Count(p => p.AskToClose());
            if (asked > 0)
                await WaitForExitAsync(processes, closeTimeout, cancellationToken);

            var remaining = processes.Where(p => !p.HasExited).ToList();
            var terminated = remaining.Where(p => p.Kill()).ToHashSet();
            await WaitForExitAsync(remaining, ExitWait, cancellationToken);
            var ended = processes.Where(p => p.HasExited).ToList();
            killed = ended.Count(terminated.Contains);
            closed = ended.Count(p => !p.IsFolderUnknown && !terminated.Contains(p));
            notEnded = processes.Except(ended).Select(p => p.Name).ToList();
        }
        finally
        {
            processes.ForEach(p => p.Dispose());
        }

        // Looked up again: a process may have been started in the meantime.
        List<InstalledProcess> left;
        try
        {
            left = InstalledProcess.Find(processNames, directory);
        }
        catch (Exception ex)
        {
            // The programs closed so far still belong in the report.
            return new ProcessCloseResult(closed, killed, [], notEnded.Distinct().ToList(), ex.Message);
        }

        try
        {
            // One that began to end since the first lookup may belong to another folder: only a wait tells it from one
            // that keeps running.
            if (left.Any(p => p.IsFolderUnknown))
                await WaitForExitAsync(left.Where(p => p.IsFolderUnknown).ToList(), ExitWait, cancellationToken);
            var running = notEnded.Concat(left.Where(p => p.CanClose && !p.HasExited).Select(p => p.Name)).Distinct().ToList();
            return new ProcessCloseResult(closed, killed, Unclosable(left), running);
        }
        finally
        {
            left.ForEach(p => p.Dispose());
        }
    }

    private static List<string> Unclosable(IEnumerable<InstalledProcess> processes) =>
        processes.Where(p => !p.CanClose).Select(p => p.Name).Distinct().ToList();

    private static async Task WaitForExitAsync(List<InstalledProcess> processes, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (processes.Any(p => !p.HasExited) && clock.Elapsed < timeout)
            await Task.Delay(ExitPollInterval, cancellationToken);
    }

    public async Task<CommandRunResult> RunAsync(CommandRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var output = new LastLines(Math.Max(1, request.MaxOutputLines), Math.Max(1, request.MaxOutputLineLength));
        var outputDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errorDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(request.FileName)
            {
                Arguments = request.Arguments ?? string.Empty,
                WorkingDirectory = request.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = TolerantUtf8,
                StandardErrorEncoding = TolerantUtf8
            },
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, e) => Collect(e.Data, output, outputDone);
        process.ErrorDataReceived += (_, e) => Collect(e.Data, output, errorDone);
        process.Exited += (_, _) => exited.TrySetResult();

        try
        {
            if (!process.Start())
                return new CommandRunResult(null, false, false, [], false, "the process did not start");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return new CommandRunResult(null, false, false, [], false, ex.Message);
        }

        // A command that reads its input gets end-of-input at once instead of waiting forever.
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The process already exited.
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var timedOut = false;
        var cancelled = false;
        var timeout = Task.Delay(request.Timeout, CancellationToken.None);
        var cancellation = Task.Delay(Timeout.Infinite, cancellationToken);
        var first = await Task.WhenAny(exited.Task, timeout, cancellation);
        if (first != exited.Task && !process.HasExited)
        {
            timedOut = first == timeout;
            cancelled = !timedOut;
            Kill(process);
            await Task.WhenAny(exited.Task, Task.Delay(ExitWait, CancellationToken.None));
        }

        await Task.WhenAny(Task.WhenAll(outputDone.Task, errorDone.Task), Task.Delay(OutputDrainWait, CancellationToken.None));

        int? exitCode = null;
        if (!timedOut && !cancelled && process.HasExited)
            exitCode = process.ExitCode;

        var (lines, truncated) = output.Snapshot();
        return new CommandRunResult(exitCode, timedOut, cancelled, lines, truncated, null);
    }

    private static void Collect(string? line, LastLines output, TaskCompletionSource done)
    {
        if (line is null)
            done.TrySetResult();
        else
            output.Add(line);
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException or AggregateException)
        {
            // AggregateException: a part of the tree could not be terminated; the command is reported as timed out anyway.
            Trace.WriteLine($"ServicesChecker: cannot kill process {process.Id}: {ex.Message}");
        }
    }

    /// <summary>
    /// The last lines of the output and error streams, in arrival order; a line longer than <paramref name="maxLength"/>
    /// is cut to it plus <see cref="LineDiff.CutMarker"/>, like a line of a file difference.
    /// </summary>
    private sealed class LastLines(int capacity, int maxLength)
    {
        private readonly Queue<string> _lines = new();
        private readonly Lock _gate = new();
        private bool _truncated;

        public void Add(string line)
        {
            lock (_gate)
            {
                if (_lines.Count == capacity)
                {
                    _lines.Dequeue();
                    _truncated = true;
                }

                if (line.Length > maxLength)
                {
                    line = string.Concat(line.AsSpan(0, maxLength), LineDiff.CutMarker);
                    _truncated = true;
                }

                _lines.Enqueue(line);
            }
        }

        public (IReadOnlyList<string> Lines, bool Truncated) Snapshot()
        {
            lock (_gate)
                return (_lines.ToList(), _truncated);
        }
    }
}
