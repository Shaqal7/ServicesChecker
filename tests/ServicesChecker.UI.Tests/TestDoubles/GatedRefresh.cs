namespace ServicesChecker.UI.Tests.TestDoubles;

/// <summary>Stands for the call a refresh makes: counts the calls and holds the first one until released.</summary>
internal sealed class GatedRefresh<T>(T result)
{
    private readonly TaskCompletionSource<T> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SignallingCounter Calls { get; } = new();

    public Task<T> InvokeAsync()
    {
        var call = Calls.Increment();
        return call == 1 ? _first.Task : Task.FromResult(result);
    }

    public void Release() => _first.TrySetResult(result);
}
