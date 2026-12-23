namespace ServicesChecker.Domain.Enums;

/// <summary>Outcome of checking, stopping or starting a Windows service, without exceptions.</summary>
public enum ServiceControlOutcome
{
    Success,

    /// <summary>The service does not exist.</summary>
    NotFound,

    /// <summary>The current user may not control the service (administrator rights required).</summary>
    AccessDenied,

    /// <summary>The service did not reach the requested state within the timeout.</summary>
    Timeout,

    /// <summary>Any other failure; the message says why.</summary>
    Failed
}
