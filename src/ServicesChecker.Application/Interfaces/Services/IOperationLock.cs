using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Mutual exclusion of operations on the same source or deployment across all ServicesChecker
/// processes of the user (GUI and <c>--mcp</c>). It never waits: a held scope is reported at once.
/// </summary>
public interface IOperationLock
{
    /// <summary>
    /// Takes all given scopes or none of them. On success the result holds a handle that releases
    /// every scope when disposed (from any thread); the operating system releases it when the process dies.
    /// </summary>
    OperationLockResult TryAcquire(params OperationScope[] scopes);
}

/// <summary>Held operation scopes. Can be passed to an operation called under the same lock.</summary>
public interface IOperationLockHandle : IDisposable
{
    IReadOnlyList<OperationScope> Scopes { get; }

    bool IsReleased { get; }

    /// <summary>Whether this handle still holds <paramref name="scope"/>.</summary>
    bool Holds(OperationScope scope);
}
