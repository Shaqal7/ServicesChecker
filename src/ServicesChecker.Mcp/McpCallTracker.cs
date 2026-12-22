namespace ServicesChecker.Mcp;

/// <summary>
/// Counts the tool calls in progress. Once shutdown begins (the client closed standard input or the host stops),
/// new calls are refused and <see cref="WaitForIdleAsync"/> completes when the last running call has finished.
/// </summary>
public sealed class McpCallTracker
{
    private readonly object _gate = new();
    private readonly TaskCompletionSource _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _running;
    private bool _shuttingDown;

    public bool IsShuttingDown
    {
        get
        {
            lock (_gate)
                return _shuttingDown;
        }
    }

    /// <summary>Registers a call; null when shutdown has begun. Dispose the handle when the call ends.</summary>
    public IDisposable? TryBegin()
    {
        lock (_gate)
        {
            if (_shuttingDown)
                return null;
            _running++;
            return new Call(this);
        }
    }

    public void BeginShutdown()
    {
        lock (_gate)
        {
            _shuttingDown = true;
            if (_running == 0)
                _idle.TrySetResult();
        }
    }

    /// <summary>Completes when shutdown has begun and no call is running.</summary>
    public Task WaitForIdleAsync() => _idle.Task;

    private void End()
    {
        lock (_gate)
        {
            _running--;
            if (_shuttingDown && _running == 0)
                _idle.TrySetResult();
        }
    }

    private sealed class Call(McpCallTracker tracker) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                tracker.End();
        }
    }
}
