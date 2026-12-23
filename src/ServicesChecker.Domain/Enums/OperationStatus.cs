namespace ServicesChecker.Domain.Enums;

/// <summary>Overall result of a package operation (fetch, deploy, rollback, update, MCP action).</summary>
public enum OperationStatus
{
    Success,

    /// <summary>Nothing to do: the package is already fetched or deployed.</summary>
    NoChange,

    /// <summary>The operation finished, but something needs attention (a service did not start, a check failed).</summary>
    Warning,

    Failed,

    /// <summary>The operation failed and the installation was restored from the backup.</summary>
    RolledBack
}
