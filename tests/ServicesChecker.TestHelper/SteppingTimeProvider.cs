namespace ServicesChecker.TestHelper;

/// <summary>
/// A UTC clock that starts at a fixed time and moves one step forward on every reading, so a short run of
/// a helper crosses a date boundary on purpose. Local time is UTC, which keeps the dates independent of the
/// machine's time zone.
/// </summary>
internal sealed class SteppingTimeProvider(DateTimeOffset start, TimeSpan step) : TimeProvider
{
    private long _readings = -1;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() =>
        start.ToUniversalTime() + step * Interlocked.Increment(ref _readings);
}
