namespace ServicesChecker.UI.Tests.TestDoubles;

/// <summary>A counter a test can await instead of sleeping. The time limit only guards against a hang.</summary>
internal sealed class SignallingCounter
{
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly List<(int Target, TaskCompletionSource Reached)> _waiters = [];
    private int _count;

    public int Count
    {
        get { lock (_gate) return _count; }
    }

    /// <returns>The count including this call.</returns>
    public int Increment()
    {
        lock (_gate)
        {
            _count++;
            foreach (var waiter in _waiters.Where(w => w.Target <= _count))
                waiter.Reached.TrySetResult();

            return _count;
        }
    }

    public Task ReachedAsync(int target)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_count >= target)
                return Task.CompletedTask;

            _waiters.Add((target, reached));
        }

        return reached.Task.WaitAsync(HangGuard);
    }
}
