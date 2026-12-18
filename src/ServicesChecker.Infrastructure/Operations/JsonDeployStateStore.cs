using System.Diagnostics;
using System.Text.Json;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Persistence;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// <c>deploy-state.json</c> next to the executable. Every read and read-modify-write holds the lock file
/// <c>locks\deploy-state.lock</c> (waiting up to <see cref="DeployStateStoreOptions.LockTimeout"/>), so
/// updates from the GUI and the <c>--mcp</c> process never overwrite each other and the replace of the
/// file never meets an open reader. Writes go to a temporary file that replaces the state file.
/// </summary>
public sealed class JsonDeployStateStore : IDeployStateStore
{
    private const int MaxReadAttempts = 5;
    private static readonly TimeSpan PollDelay = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(50);

    private readonly IFileSystemService _fileSystem;
    private readonly DeployStateStoreOptions _options;

    // Callers in this process queue here instead of polling the lock file against each other.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonDeployStateStore(IFileSystemService fileSystem, DeployStateStoreOptions options)
    {
        _fileSystem = fileSystem;
        _options = options;
    }

    private string StatePath => Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.DeployState);

    private string LockPath => Path.Combine(
        _fileSystem.GetAppDirectory(), ConfigurationFiles.LocksDirectoryName, ConfigurationFiles.DeployStateLockFileName);

    public async Task<DeployStateReadResult> ReadAsync(CancellationToken cancellationToken = default)
    {
        var (guard, failure) = await EnterAsync(cancellationToken);
        if (guard is null)
            return new DeployStateReadResult(new DeployState(), [new OperationMessage(OperationCodes.StateUnreadable, failure!)]);

        using (guard)
            return await LoadAsync();
    }

    public async Task<DeployStateUpdateResult> UpdateAsync(Func<DeployState, DeployState> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        var (guard, failure) = await EnterAsync(cancellationToken);
        if (guard is null)
            return new DeployStateUpdateResult(false, new DeployState(), [], new OperationMessage(OperationCodes.StateNotSaved, failure!));

        using (guard)
        {
            var current = await LoadAsync();

            // An existing file that cannot be read is not "empty": writing would destroy it.
            var unreadable = current.Warnings.FirstOrDefault(w => w.Code == OperationCodes.StateUnreadable);
            if (unreadable is not null)
            {
                return new DeployStateUpdateResult(false, current.State, current.Warnings,
                    new OperationMessage(OperationCodes.StateNotSaved, unreadable.Arguments.FirstOrDefault() ?? string.Empty));
            }

            var next = update(current.State) ?? throw new InvalidOperationException("The state update returned null.");

            try
            {
                // Not cancellable once the new state is computed: the caller has already acted on it.
                await AtomicFileWriter.WriteAllTextAsync(
                    StatePath, JsonSerializer.Serialize(next, OperationJson.Indented), CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new DeployStateUpdateResult(false, next, current.Warnings, new OperationMessage(OperationCodes.StateNotSaved, ex.Message));
            }

            return new DeployStateUpdateResult(true, next, current.Warnings, null);
        }
    }

    private async Task<DeployStateReadResult> LoadAsync()
    {
        var path = StatePath;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(path))
                    return new DeployStateReadResult(new DeployState(), [new OperationMessage(OperationCodes.StateMissing)]);

                var text = await File.ReadAllTextAsync(path);
                var state = JsonSerializer.Deserialize<DeployState>(text, OperationJson.Indented);
                return state is null
                    ? Corrupted("the file contains no state object")
                    : new DeployStateReadResult(state.WithCaseInsensitiveKeys(), []);
            }
            catch (JsonException ex)
            {
                return Corrupted(ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another program (an editor, a virus scanner) may hold the file for a moment.
                if (attempt < MaxReadAttempts)
                {
                    await Task.Delay(ReadRetryDelay);
                    continue;
                }

                return new DeployStateReadResult(new DeployState(), [new OperationMessage(OperationCodes.StateUnreadable, ex.Message)]);
            }
        }

        static DeployStateReadResult Corrupted(string reason) =>
            new(new DeployState(), [new OperationMessage(OperationCodes.StateCorrupted, reason)]);
    }

    /// <summary>
    /// Takes the in-process gate and then the lock file, both within the lock timeout.
    /// Returns the guard, or null with the reason.
    /// </summary>
    private async Task<(IDisposable? Guard, string? Failure)> EnterAsync(CancellationToken cancellationToken)
    {
        var timeout = _options.LockTimeout;
        var stopwatch = Stopwatch.StartNew();
        if (!await _gate.WaitAsync(timeout, cancellationToken))
            return (null, TimeoutReason(timeout));

        try
        {
            var lockPath = LockPath;
            string? lastFailure = null;
            while (true)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
                    var stream = LockFile.TryOpen(lockPath);
                    if (stream is not null)
                        return (new Guard(stream, _gate), null);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    lastFailure = ex.Message;
                }

                if (stopwatch.Elapsed >= timeout)
                {
                    _gate.Release();
                    return (null, lastFailure is null ? TimeoutReason(timeout) : $"cannot open the state lock: {lastFailure}");
                }

                await Task.Delay(PollDelay, cancellationToken);
            }
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    private static string TimeoutReason(TimeSpan timeout) =>
        $"another process kept the state locked for more than {timeout.TotalSeconds:0.#} s";

    private sealed class Guard(FileStream stream, SemaphoreSlim gate) : IDisposable
    {
        public void Dispose()
        {
            stream.Dispose();
            gate.Release();
        }
    }
}
