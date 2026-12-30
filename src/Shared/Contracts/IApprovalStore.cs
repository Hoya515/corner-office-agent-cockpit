using CornerOffice.Cockpit.Shared;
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
    /// Mark a claimed command as verified or failed, recording the outcome.
    /// Only the worker that holds the claim may complete it, and only with the
    /// claim token returned by ClaimNextDueAsync for the current claim attempt.
    /// R2-004: The result is explicitly typed — callers must report Success or
    /// Failure rather than relying on string-based outcome inference. The
    /// outcomeMessage is a human-readable description stored alongside the
    /// typed result but never used to infer success or failure.
    /// </summary>
    Task CompleteAsync(string commandId, string claimToken,
        CommandExecutionResult result, string? outcomeMessage,
        CancellationToken ct = default);

    /// <summary>
    /// Record that a claimed command has been dispatched to the external system;
    /// the effect is in flight. Transition: claimed → dispatched.
    /// </summary>
    Task DispatchAsync(string commandId, string claimToken, CancellationToken ct = default);

    /// <summary>
    /// Record that the external system acknowledged the command.
    /// Transition: dispatched → acknowledged.
    /// </summary>
    Task AcknowledgeAsync(string commandId, string claimToken, CancellationToken ct = default);

    /// <summary>
    /// Record that the command's external effect was verified complete.
    /// Transition: acknowledged → verified — the only terminal success state.
    /// </summary>
    Task VerifyAsync(string commandId, string claimToken, string? verifiedOutcome,
        CancellationToken ct = default);

    /// <summary>
    /// Mark unclaimed commands whose expiration has passed as expired so they
    /// are no longer offered for claiming. Returns the number of commands
    /// marked. Expired commands are not auto-retried.
    /// </summary>
    Task<int> MarkExpiredAsync(CancellationToken ct = default);

    /// <summary>
    /// Reconciles claims whose claim lease has expired.
    /// Idempotent claims are reset to queued (safe to retry) and returned.
    /// Non-idempotent claims become uncertain and are not auto-retried.
    /// </summary>
    Task<IReadOnlyList<Command>> ReconcileStaleClaimsAsync(CancellationToken ct = default);

    /// <summary>
    /// Operator reconciliation for an uncertain (non-idempotent, expired claim)
    /// command. After inspecting external state, the operator may re-enqueue
    /// (reset to queued) or permanently fail the command. Returns true when the
    /// command was in uncertain state and was re-enqueued.
    /// </summary>
    Task<bool> ResolveUncertainAsync(string commandId, bool reenqueue,
        CancellationToken ct = default);

    /// <summary>
    /// Recovers commands stuck in dispatched or acknowledged state after a
    /// worker interruption or restart. Commands in these intermediate states
    /// may have had their external effect partially performed. Idempotent
    /// commands are reset to queued (safe to retry); non-idempotent commands
    /// are transitioned to uncertain (operator review required).
    /// </summary>
    Task<IReadOnlyList<Command>> RecoverInterruptedCommandsAsync(CancellationToken ct = default);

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
