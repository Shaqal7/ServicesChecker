namespace ServicesChecker.Domain.Enums;

/// <summary>Result of one step of an operation.</summary>
public enum StepResult
{
    Success,
    Skipped,
    Warning,
    Failed
}
