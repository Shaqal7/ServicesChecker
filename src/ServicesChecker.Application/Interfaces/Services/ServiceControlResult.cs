using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>Result of a service check, stop or start: an outcome plus a reason for anything but success.</summary>
public sealed record ServiceControlResult(ServiceControlOutcome Outcome, string? Message = null)
{
    public static ServiceControlResult Success { get; } = new(ServiceControlOutcome.Success);

    public bool Succeeded => Outcome == ServiceControlOutcome.Success;
}
