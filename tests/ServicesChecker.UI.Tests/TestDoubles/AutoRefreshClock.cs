using Microsoft.Extensions.Time.Testing;

namespace ServicesChecker.UI.Tests.TestDoubles;

/// <summary>A fake clock that reports every timer created, so a test advances it only once a loop waits on it.</summary>
internal sealed class AutoRefreshClock : FakeTimeProvider
{
    public SignallingCounter Timers { get; } = new();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        Timers.Increment();
        return timer;
    }
}
