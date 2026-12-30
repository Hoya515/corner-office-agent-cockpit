namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Recovery service for the event store. Handles persistent event cursors,
/// deduplication, and reconciliation of out-of-order events.
///
/// Per the spec:
///   * Persistent event cursors support deduplication and reconciliation of
///     out-of-order events.
///   * Distinguish between unknown/stale and offline; recovery after sleep/restart.
///   * Commands use unique IDs, expirations, and preconditions; reconcile uncertain
///     outcomes before reissuing.
///   * Record decisions separately from dispatch, acknowledgement, and verified
///     outcome.
/// </summary>
public sealed class RecoveryService
{
    private readonly OfficeDatabase _db;
    private readonly IEventStore _eventStore;
    private readonly IApprovalStore _approvalStore;
    private readonly ICommandQueue _commandQueue;

    public RecoveryService(OfficeDatabase db, IEventStore eventStore,
        IApprovalStore approvalStore, ICommandQueue commandQueue)
    {
        _db = db;
        _eventStore = eventStore;
        _approvalStore = approvalStore;
        _commandQueue = commandQueue;
    }

    /// <summary>
    /// Gets the current cursor position for a session. Returns 0 if no events exist.
    /// This is the recovery point after sleep/restart — callers resume reading from
    /// this cursor.
    /// </summary>
    public async Task<long> GetSessionCursorAsync(string sessionId,
        CancellationToken ct = default)
    {
        return await _eventStore.GetCursorAsync(sessionId, ct);
    }

    /// <summary>
    /// Reads events since the given cursor for a session, used for replay after
    /// recovery. Returns events in cursor order.
    /// </summary>
    public async Task<IReadOnlyList<Event>> ReplayEventsSinceAsync(string sessionId,
        long afterCursor, CancellationToken ct = default)
    {
        return await _eventStore.ReadSinceAsync(sessionId, afterCursor, ct);
    }

    /// <summary>
    /// Detects gaps in event cursors for a session. A gap occurs when the difference
    /// between consecutive cursors is greater than 1, indicating potentially missed
    /// events. Returns a list of (cursor, nextCursor) pairs where gaps exist.
    /// </summary>
    public async Task<IReadOnlyList<(long Cursor, long NextCursor)>> DetectCursorGapsAsync(
        string sessionId, CancellationToken ct = default)
    {
        var gaps = new List<(long, long)>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT e1.cursor, MIN(e2.cursor)
FROM events e1
JOIN events e2 ON e2.session_id = e1.session_id AND e2.cursor > e1.cursor
WHERE e1.session_id = @sessionId
GROUP BY e1.cursor
HAVING MIN(e2.cursor) - e1.cursor > 1
ORDER BY e1.cursor";
        cmd.Parameters.AddWithValue("@sessionId", sessionId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            gaps.Add((reader.GetInt64(0), reader.GetInt64(1)));
        }
        return gaps;
    }

    /// <summary>
    /// Checks whether a session appears stale (no events within the stale threshold).
    /// A stale session may indicate the agent is disconnected or offline.
    /// Returns true if the session's last event is older than the threshold.
    /// </summary>
    public async Task<bool> IsSessionStaleAsync(string sessionId,
        TimeSpan staleThreshold, CancellationToken ct = default)
    {
        var cursor = await _eventStore.GetCursorAsync(sessionId, ct);
        if (cursor == 0)
            return false; // no events yet, not stale

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT MAX(occurred_at)
FROM events
WHERE session_id = @sessionId";
        cmd.Parameters.AddWithValue("@sessionId", sessionId);

        var result = await cmd.ExecuteScalarAsync(ct);
        if (result is null || result == DBNull.Value)
            return false;

        var lastEventAt = DateTimeOffset.Parse((string)result);
        var age = DateTimeOffset.UtcNow - lastEventAt;
        return age > staleThreshold;
    }

    /// <summary>
    /// Reconciles an approval request's staleness against the current target
    /// revision. Returns true if the approval is stale and should not be acted upon.
    /// Unknown approval IDs fail closed (return true).
    /// </summary>
    public async Task<bool> CheckApprovalStalenessAsync(string approvalId,
        CancellationToken ct = default)
    {
        return await _approvalStore.IsStaleAsync(approvalId, ct);
    }

    /// <summary>
    /// Lists all non-idempotent expired claims that require operator reconciliation.
    /// These commands may have already had their external effect performed, or the
    /// worker may still be running. Blind retry is not safe.
    /// </summary>
    public async Task<IReadOnlyList<Command>> ListCommandsNeedingReconciliationAsync(
        CancellationToken ct = default)
    {
        return await _commandQueue.ListStaleClaimsAsync(ct);
    }

    /// <summary>
    /// Recovers commands stuck in dispatched or acknowledged state after a worker
    /// interruption or restart. Commands in these intermediate states may have had
    /// their external effect partially performed. Idempotent commands are reset to
    /// queued (safe to retry); non-idempotent commands are transitioned to uncertain
    /// (operator review required).
    /// </summary>
    public async Task<IReadOnlyList<Command>> RecoverInterruptedCommandsAsync(
        CancellationToken ct = default)
    {
        return await _commandQueue.RecoverInterruptedCommandsAsync(ct);
    }

    /// <summary>
    /// Safely retries idempotent expired claims. Only commands marked IsIdempotent
    /// are reset to pending and returned. Non-idempotent claims are left untouched
    /// for operator review.
    /// </summary>
    public async Task<IReadOnlyList<Command>> RetryIdempotentExpiredClaimsAsync(
        CancellationToken ct = default)
    {
        return await _commandQueue.ReconcileStaleClaimsAsync(ct);
    }

    /// <summary>
    /// Gets a recovery summary for a session: cursor, gap count, staleness, and
    /// pending command count. Useful for dashboard health display.
    /// </summary>
    public async Task<SessionRecoverySummary> GetRecoverySummaryAsync(string sessionId,
        TimeSpan staleThreshold, CancellationToken ct = default)
    {
        var cursor = await _eventStore.GetCursorAsync(sessionId, ct);
        var gaps = await DetectCursorGapsAsync(sessionId, ct);
        var stale = await IsSessionStaleAsync(sessionId, staleThreshold, ct);

        return new SessionRecoverySummary
        {
            SessionId = sessionId,
            Cursor = cursor,
            GapCount = gaps.Count,
            IsStale = stale,
            StaleThreshold = staleThreshold
        };
    }

    /// <summary>
    /// Reconciles uncertain command outcomes after restart. For each pending,
    /// claimed, dispatched, or acknowledged command, determines whether its
    /// external effect may have already been applied. Returns commands that are
    /// safe to retry (idempotent) and commands that need operator review
    /// (non-idempotent).
    /// </summary>
    public async Task<CommandReconciliationResult> ReconcileAfterRestartAsync(
        CancellationToken ct = default)
    {
        var pending = await _commandQueue.ListPendingAsync(ct);
        var staleClaims = await _commandQueue.ListStaleClaimsAsync(ct);
        var interrupted = await _commandQueue.RecoverInterruptedCommandsAsync(ct);

        var safeToRetry = new List<Command>();
        var needsOperatorReview = new List<Command>();

        foreach (var cmd in pending)
        {
            // Pending commands haven't been claimed yet; safe to attempt if idempotent.
            if (cmd.IsIdempotent)
                safeToRetry.Add(cmd);
            else
                needsOperatorReview.Add(cmd);
        }

        foreach (var cmd in staleClaims)
        {
            // Expired claims: idempotent ones can be retried, non-idempotent need review.
            if (cmd.IsIdempotent)
                safeToRetry.Add(cmd);
            else
                needsOperatorReview.Add(cmd);
        }

        foreach (var cmd in interrupted)
        {
            // Recovered interrupted commands: idempotent ones are back in queued
            // (safe to retry), non-idempotent ones are now uncertain (need review).
            if (cmd.IsIdempotent)
                safeToRetry.Add(cmd);
            else
                needsOperatorReview.Add(cmd);
        }

        return new CommandReconciliationResult
        {
            SafeToRetry = safeToRetry,
            NeedsOperatorReview = needsOperatorReview,
            ReconciledAt = DateTimeOffset.UtcNow
        };
    }
}

/// <summary>
/// Summary of recovery state for a session.
/// </summary>
public sealed class SessionRecoverySummary
{
    public string SessionId { get; set; } = string.Empty;
    public long Cursor { get; set; }
    public int GapCount { get; set; }
    public bool IsStale { get; set; }
    public TimeSpan StaleThreshold { get; set; }
}

/// <summary>
/// Result of reconciling commands after a restart.
/// </summary>
public sealed class CommandReconciliationResult
{
    public IReadOnlyList<Command> SafeToRetry { get; set; } = Array.Empty<Command>();
    public IReadOnlyList<Command> NeedsOperatorReview { get; set; } = Array.Empty<Command>();
    public DateTimeOffset ReconciledAt { get; set; }
}
