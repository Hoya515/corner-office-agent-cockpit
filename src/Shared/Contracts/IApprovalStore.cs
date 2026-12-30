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
    Task<string> EnqueueAsync(Command command, CancellationToken ct = default);
    Task<Command?> DequeueDueAsync(CancellationToken ct = default);
    Task CompleteAsync(string commandId, string? outcome, CancellationToken ct = default);
    Task<IReadOnlyList<Command>> ListPendingAsync(CancellationToken ct = default);
}
