using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>Outcome of <see cref="IOperationLock.TryAcquire"/>: a handle or the reason there is none.</summary>
public sealed class OperationLockResult
{
    private OperationLockResult(IOperationLockHandle? handle, OperationMessage? error)
    {
        Handle = handle;
        Error = error;
    }

    /// <summary>The held scopes; null when the lock was not taken.</summary>
    public IOperationLockHandle? Handle { get; }

    /// <summary>
    /// Why the lock was not taken: <see cref="OperationCodes.OperationInProgress"/> (another operation holds
    /// the item) or <see cref="OperationCodes.LockUnavailable"/> (the lock file cannot be used).
    /// </summary>
    public OperationMessage? Error { get; }

    public bool Acquired => Handle is not null;

    public static OperationLockResult Success(IOperationLockHandle handle) => new(handle, null);

    public static OperationLockResult Failure(OperationMessage error) => new(null, error);
}
