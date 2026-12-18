namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Outcome of the request to apply a downloaded update: either the update script was started,
/// or the update was refused because other processes of the same executable are still running.
/// </summary>
public sealed record UpdateApplyResult
{
    public IReadOnlyList<int> BlockingProcessIds { get; }

    public bool IsBlocked => BlockingProcessIds.Count > 0;

    private UpdateApplyResult(IReadOnlyList<int> blockingProcessIds) => BlockingProcessIds = blockingProcessIds;

    public static UpdateApplyResult Started { get; } = new([]);

    public static UpdateApplyResult BlockedBy(IEnumerable<int> processIds) => new(processIds.Distinct().Order().ToArray());
}
