namespace ServicesChecker.Domain.Entities;

/// <summary>Codes of <see cref="OperationMessage"/> shared by every operation.</summary>
public static class OperationCodes
{
    /// <summary>Another operation holds the item. Arguments: item name.</summary>
    public const string OperationInProgress = "operationInProgress";

    /// <summary>The lock could not be taken for a reason other than another operation. Arguments: scope, reason.</summary>
    public const string LockUnavailable = "lockUnavailable";

    /// <summary><c>deploy-state.json</c> does not exist; the state is empty. No arguments.</summary>
    public const string StateMissing = "stateMissing";

    /// <summary><c>deploy-state.json</c> cannot be parsed; the state is empty. Arguments: reason.</summary>
    public const string StateCorrupted = "stateCorrupted";

    /// <summary><c>deploy-state.json</c> could not be read (lock timeout, I/O error); the state is empty. Arguments: reason.</summary>
    public const string StateUnreadable = "stateUnreadable";

    /// <summary>The state change was not written. Arguments: reason.</summary>
    public const string StateNotSaved = "stateNotSaved";
}
