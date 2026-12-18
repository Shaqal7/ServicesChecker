using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Access to <c>deploy-state.json</c>, shared by the GUI and the <c>--mcp</c> process. Every read and
/// every read-modify-write happens under a short inter-process lock, so no update is lost and a writer
/// never meets an open reader. Nothing here throws for a missing, broken or unwritable file.
/// </summary>
public interface IDeployStateStore
{
    /// <summary>
    /// Reads the state. A missing, broken or unreadable file gives an empty state and a warning.
    /// Waiting for the lock honours <paramref name="cancellationToken"/>.
    /// </summary>
    Task<DeployStateReadResult> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the current state, applies <paramref name="update"/> and writes the result, all under the lock.
    /// <paramref name="update"/> runs while other processes wait, so it must be short and must not do I/O.
    /// A failed write gives <see cref="DeployStateUpdateResult.Saved"/> false with
    /// <see cref="OperationCodes.StateNotSaved"/>, not an exception.
    /// </summary>
    Task<DeployStateUpdateResult> UpdateAsync(Func<DeployState, DeployState> update, CancellationToken cancellationToken = default);
}

/// <summary>State read from <c>deploy-state.json</c> with the warnings of reading it.</summary>
public sealed record DeployStateReadResult(DeployState State, IReadOnlyList<OperationMessage> Warnings);

/// <summary>
/// Outcome of a state update. <see cref="State"/> is the written state when <see cref="Saved"/>,
/// otherwise the state the update was computed from (or would have been).
/// </summary>
public sealed record DeployStateUpdateResult(
    bool Saved,
    DeployState State,
    IReadOnlyList<OperationMessage> Warnings,
    OperationMessage? Error);
