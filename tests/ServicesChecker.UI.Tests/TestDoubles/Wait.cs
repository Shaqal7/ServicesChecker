namespace ServicesChecker.UI.Tests.TestDoubles;

internal static class Wait
{
    /// <summary>Polls until the condition holds; view models start loading from their constructors.</summary>
    public static async Task UntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition was not met in time.");
            await Task.Delay(20);
        }
    }
}
