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

/// <summary>
/// Authoritative grant store for permission checks.
///
/// Effective rights = project policy ∩ actual provider permissions. This store
/// represents the project-policy side: whether a principal (employee/session)
/// is granted an action on a scope/target. It is consulted by PermissionPolicy
/// alongside role presets and provider capabilities.
///
/// Until a real grant store is implemented, PermissionPolicy runs in fail-closed
/// scaffold mode: scope-dependent actions are denied unless a grant can be
/// confirmed.
/// </summary>
public interface IGrantStore
{
    /// <summary>
    /// Returns true if the principal is authoritatively granted the action on the
    /// given scope. Returns false when no grant exists or the store is not yet
    /// implemented (fail closed).
    /// </summary>
    Task<bool> IsGrantedAsync(string principalId, string scope, string action,
        CancellationToken ct = default);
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
    /// Only the worker that holds the claim may complete it, and only with the
    /// claim token returned by ClaimNextDueAsync for the current claim attempt.
    /// Throws if the command is not claimed, the token does not match, or the
    /// command is no longer claimed (e.g. its lease expired and it was
    /// reclaimed with a different token).
    /// </summary>
    Task CompleteAsync(string commandId, string claimToken, string? outcome,
        CancellationToken ct = default);

    /// <summary>
    /// Reconciles claims whose claim lease has expired.
    /// Resets only idempotent claims back to pending (safe to retry).
    /// Non-idempotent claims are left in 'claimed' and must be reconciled manually.
    /// </summary>
    Task<IReadOnlyList<Command>> ReconcileStaleClaimsAsync(CancellationToken ct = default);

    /// <summary>
    /// Lists all expired claims (idempotent and non-idempotent) without modifying
    /// them. Non-idempotent entries require operator reconciliation before retry.
    /// </summary>
    Task<IReadOnlyList<Command>> ListStaleClaimsAsync(CancellationToken ct = default);

    /// <summary>List all pending, unexpired, unclaimed commands.</summary>
    Task<IReadOnlyList<Command>> ListPendingAsync(CancellationToken ct = default);

    /// <summary>List all currently claimed commands.</summary>
    Task<IReadOnlyList<Command>> ListClaimedAsync(CancellationToken ct = default);
}
