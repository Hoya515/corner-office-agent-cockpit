using CornerOffice.Cockpit.Shared.Models;

namespace CornerOffice.Cockpit.Shared.Contracts;

/// <summary>
/// Durable, append-only store for approval requests and boss stamp decisions.
/// Decisions are recorded separately from dispatch, acknowledgement, and verified outcome.
/// Disconnected, expired, ambiguous, or stale high-risk approvals fail closed.
/// </summary>
public interface IApprovalStore
{
    Task<string> CreateApprovalAsync(ApprovalRequest request, CancellationToken ct = default);
    Task<Decision> RecordDecisionAsync(string approvalId, string actor, StampOutcome outcome,
        string? comment, CancellationToken ct = default);
    Task<ApprovalRequest?> GetApprovalAsync(string approvalId, CancellationToken ct = default);
    Task<Decision?> GetDecisionAsync(string approvalId, CancellationToken ct = default);
    Task<IReadOnlyList<Decision>> ListDecisionsAsync(string? targetType = null,
        string? targetId = null, CancellationToken ct = default);
    Task<bool> IsStaleAsync(string approvalId, CancellationToken ct = default);
    Task RecordDispatchStatusAsync(string approvalId, string status, string? verifiedOutcome,
        CancellationToken ct = default);
}

public interface IEventStore
{
    Task AppendAsync(Event @event, CancellationToken ct = default);
    Task<IReadOnlyList<Event>> ReadSinceAsync(string sessionId, long afterCursor,
        CancellationToken ct = default);
    Task<long> GetCursorAsync(string sessionId, CancellationToken ct = default);
}

public interface ICommandQueue
{
    /// <summary>Enqueue a new command with unique ID, expiration, and preconditions.</summary>
    Task<string> EnqueueAsync(Command command, CancellationToken ct = default);

    /// <summary>
    /// Atomically claim the earliest due, unexpired, unclaimed command for a worker.
    /// Returns null when none is available.
    /// </summary>
    Task<Command?> ClaimNextDueAsync(string workerId, CancellationToken ct = default);

    /// <summary>
    /// Mark a claimed command as completed or failed, recording the outcome.
    /// Only the worker that holds the claim may complete it.
    /// </summary>
    Task CompleteAsync(string commandId, string workerId, string? outcome,
        CancellationToken ct = default);

    /// <summary>
    /// Reclaim commands whose claim lease has expired (claimed but never completed).
    /// Returns commands reset to pending for retry.
    /// </summary>
    Task<IReadOnlyList<Command>> ReconcileStaleClaimsAsync(CancellationToken ct = default);

    /// <summary>List all pending, unexpired, unclaimed commands.</summary>
    Task<IReadOnlyList<Command>> ListPendingAsync(CancellationToken ct = default);

    /// <summary>List all currently claimed commands.</summary>
    Task<IReadOnlyList<Command>> ListClaimedAsync(CancellationToken ct = default);
}
