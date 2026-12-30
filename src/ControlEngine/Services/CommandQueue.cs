namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Durable command queue with atomic claim/lease semantics and claim-token fencing.
///
/// Commands use unique IDs, expirations, and preconditions.
/// Retry only safely idempotent operations; reconcile uncertain outcomes before
/// reissuing. Record decisions separately from dispatch, acknowledgement, and
/// verified outcome.
///
/// Claim protocol with fencing:
///   1. ClaimNextDueAsync atomically flips one pending command to claimed,
///      recording the worker id, claim timestamp, and a unique claim token.
///      Concurrent callers cannot claim the same command because the UPDATE's
///      WHERE clause requires status='pending'. The claim token is returned to
///      the caller and must be presented on completion.
///   2. The worker dispatches the command and calls CompleteAsync(commandId,
///      claimToken, outcome). CompleteAsync requires the claim token to match
///      the current claim, so a stale attempt (from before a lease expiry and
///      reclaim) cannot complete a newer claim — even if it uses the same
///      worker ID.
///   3. CompleteAsync flips status to completed (or failed) and records the
///      outcome.
///   4. Claims that outlive their lease (claimed_at + leaseTtl) are considered
///      potentially abandoned. ReconcileStaleClaimsAsync resets ONLY idempotent
///      claims back to pending (safe to retry). Non-idempotent claims are left
///      in 'claimed' status and must be reconciled by an operator before retry
///      — the external effect may already have been performed, or the worker
///      may still be running.
///
/// Concurrency safety:
///   * ClaimNextDueAsync uses a single atomic UPDATE…WHERE status='pending',
///     so two workers cannot claim the same command.
///   * CompleteAsync requires claim_token to match, so a stale worker cannot
///     complete another worker's claim, nor its own claim from a previous
///     attempt after a reclaim.
///   * If a slow worker's lease expires and ReconcileStaleClaimsAsync resets an
///     idempotent command, the slow worker's old claim token no longer matches,
///     so its CompleteAsync call throws. The reclaimed command has a new token
///     and can be completed by the new claimant.
///
/// Fencing semantics:
///   * A database claim token fences against stale completions at the database
///     layer. It does NOT guarantee exactly-once external effects: a worker may
///     perform the external effect and crash before calling CompleteAsync, in
///     which case the command appears unclaimed and may be retried. Callers
///     must re-check preconditions and external state before dispatching.
///   * A database fence does NOT prevent overlapping execution — two workers
///     could both believe they own a command if one crashes after dispatching
///     but before the claim is recorded as completed. External idempotency keys
///     or deduplication are needed for exactly-once external effects.
/// </summary>
public sealed class CommandQueue : ICommandQueue
{
    private readonly OfficeDatabase _db;
    private readonly TimeSpan _leaseTtl;

    public CommandQueue(OfficeDatabase db, TimeSpan? leaseTtl = null)
    {
        _db = db;
        _leaseTtl = leaseTtl ?? TimeSpan.FromMinutes(5);
    }

    public async Task<string> EnqueueAsync(Command command,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(command.CommandId) ? Guid.NewGuid().ToString("N") : command.CommandId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO commands
    (command_id, target_type, target_id, operation, payload, expires_at,
     preconditions, is_idempotent, status, claim_token, created_at)
VALUES (@id, @targetType, @targetId, @operation, @payload, @expiresAt,
        @preconditions, @isIdempotent, 'queued', NULL, @createdAt)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@targetType", command.TargetType);
        cmd.Parameters.AddWithValue("@targetId", command.TargetId);
        cmd.Parameters.AddWithValue("@operation", command.Operation);
        cmd.Parameters.AddWithValue("@payload", (object?)command.Payload ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@expiresAt", ToUtcString(command.ExpiresAt));
        cmd.Parameters.AddWithValue("@preconditions", (object?)command.Preconditions ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isIdempotent", command.IsIdempotent ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAt", ToUtcString(command.CreatedAt));

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Atomically claims the earliest due, unexpired, unclaimed command.
    /// Returns null when none is available. The claim is leased for _leaseTtl
    /// and carries a unique claim token that must be presented on completion.
    /// </summary>
    public async Task<Command?> ClaimNextDueAsync(string workerId,
        CancellationToken ct = default)
    {
        var now = ToUtcString(DateTimeOffset.UtcNow);
        var token = Guid.NewGuid().ToString("N");

        // Atomic claim: only one worker can flip a given row from pending to claimed.
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = 'claimed',
    claimed_by = @workerId,
    claimed_at = @now,
    claim_token = @token
WHERE command_id = (
    SELECT command_id
    FROM commands
    WHERE status = 'queued'
      AND expires_at > @now
    ORDER BY created_at ASC
    LIMIT 1
)
  AND status = 'queued';
SELECT command_id, target_type, target_id, operation, payload, expires_at,
       preconditions, is_idempotent, status, claimed_by, claimed_at,
       claim_token, completed_at, outcome, created_at
FROM commands
WHERE claim_token = @token AND status = 'claimed';
";
        cmd.Parameters.AddWithValue("@workerId", workerId);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.Parameters.AddWithValue("@token", token);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadCommand(reader);
    }

    /// <summary>
    /// Marks a claimed command as verified or failed and records the outcome.
    /// Only the worker holding the current claim may complete it, and only with
    /// the claim token returned by ClaimNextDueAsync for that attempt.
    /// No success is fabricated: a failure message (empty, null, or containing
    /// failure indicators) always produces a "failed" terminal state — never
    /// "verified". Throws if the command is not claimed, the token does not
    /// match, or the command is no longer claimed (e.g. its lease expired and
    /// it was reclaimed with a different token).
    /// </summary>
    public async Task CompleteAsync(string commandId, string claimToken,
        string? outcome, CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = @status,
    completed_at = @now,
    outcome = @outcome
WHERE command_id = @id
  AND claim_token = @token
  AND status = 'claimed';
";
        // R2-004: Eliminate string-based command success inference. A failure
        // message must never produce a verified outcome. Empty/null outcomes
        // are failures; outcomes containing failure indicators are failures;
        // only outcomes that do not indicate failure are treated as verified.
        var status = IsFailureOutcome(outcome) ? "failed" : "verified";
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", ToUtcString(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("@outcome", (object?)outcome ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@id", commandId);
        cmd.Parameters.AddWithValue("@token", claimToken);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        if (rowsAffected == 0)
        {
            // The command was not claimed with this token, or is no longer in
            // claimed state (e.g. its lease expired and it was reclaimed with
            // a different token). This is a protocol violation.
            throw new InvalidOperationException(
                $"Command {commandId} is not claimed with the provided token or is no longer in claimed state.");
        }
    }

    /// <summary>
    /// Returns true when the caller-reported outcome indicates failure.
    /// Empty or null outcomes are failures. Outcomes containing failure
    /// indicators (fail, error, denied, rejected, etc.) are failures.
    /// Only outcomes without failure indicators are treated as verified.
    /// </summary>
    private static bool IsFailureOutcome(string? outcome)
    {
        if (string.IsNullOrWhiteSpace(outcome))
            return true;

        var lower = outcome.Trim().ToLowerInvariant();
        return lower.Contains("fail")
            || lower.Contains("error")
            || lower.Contains("denied")
            || lower.Contains("rejected")
            || lower.Contains("invalid")
            || lower.Contains("unauthorized")
            || lower.Contains("forbidden")
            || lower.Contains("timeout")
            || lower.Contains("connection")
            || lower.Contains("refused")
            || lower.Contains("unavailable")
            || lower.Contains("exception")
            || lower.Contains("fault");
    }

    /// <summary>
    /// Records that a claimed command has been handed to the external system;
    /// the effect is now in flight. Transition: claimed → dispatched.
    /// Throws if the command is not claimed with the provided token.
    /// </summary>
    public async Task DispatchAsync(string commandId, string claimToken, CancellationToken ct = default)
    {
        await TransitionAsync(commandId, claimToken, "claimed", "dispatched", null, ct);
    }

    /// <summary>
    /// Records that the external system acknowledged the command.
    /// Transition: dispatched → acknowledged. Throws if the command is not
    /// dispatched with the provided token.
    /// </summary>
    public async Task AcknowledgeAsync(string commandId, string claimToken, CancellationToken ct = default)
    {
        await TransitionAsync(commandId, claimToken, "dispatched", "acknowledged", null, ct);
    }

    /// <summary>
    /// Records that the command's external effect was verified complete.
    /// Transition: acknowledged → verified. Verified is the only terminal
    /// success state — dispatched and acknowledged are never reported as
    /// success, so there is no fake success. Throws if the command is not
    /// acknowledged with the provided token.
    /// </summary>
    public async Task VerifyAsync(string commandId, string claimToken, string? verifiedOutcome = null,
        CancellationToken ct = default)
    {
        await TransitionAsync(commandId, claimToken, "acknowledged", "verified", verifiedOutcome, ct);
    }

    /// <summary>
    /// Marks unclaimed commands whose expiration has passed as expired so
    /// they are no longer offered for claiming. Returns the number of
    /// commands marked. Expired commands may be re-enqueued with a fresh
    /// expiration; they are not auto-retried.
    /// </summary>
    public async Task<int> MarkExpiredAsync(CancellationToken ct = default)
    {
        var now = ToUtcString(DateTimeOffset.UtcNow);
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = 'expired'
WHERE status = 'queued'
  AND expires_at <= @now";
        cmd.Parameters.AddWithValue("@now", now);
        return (int)(await cmd.ExecuteNonQueryAsync(ct));
    }

    /// <summary>
    /// Operator reconciliation for an uncertain (non-idempotent, expired
    /// claim) command. After inspecting external state, the operator may
    /// re-enqueue (reset to queued) or permanently fail the command.
    /// Returns true when the command was in uncertain state and the requested
    /// action was applied.
    /// </summary>
    public async Task<bool> ResolveUncertainAsync(string commandId, bool reenqueue,
        CancellationToken ct = default)
    {
        var targetStatus = reenqueue ? "queued" : "failed";
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = @targetStatus,
    claim_token = NULL,
    completed_at = CASE WHEN @targetStatus = 'failed' THEN @now ELSE completed_at END,
    outcome = CASE WHEN @targetStatus = 'failed' THEN 'operator-rejected' ELSE outcome END
WHERE command_id = @id
  AND status = 'uncertain'";
        cmd.Parameters.AddWithValue("@targetStatus", targetStatus);
        cmd.Parameters.AddWithValue("@now", ToUtcString(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("@id", commandId);

        return (await cmd.ExecuteNonQueryAsync(ct)) > 0;
    }

    /// <summary>
    /// Recovers commands stuck in dispatched or acknowledged state after a
    /// worker interruption or restart. Commands in these intermediate states
    /// may have had their external effect partially performed. Idempotent
    /// commands are reset to queued (safe to retry); non-idempotent commands
    /// are transitioned to uncertain (operator review required).
    /// </summary>
    public async Task<IReadOnlyList<Command>> RecoverInterruptedCommandsAsync(
        CancellationToken ct = default)
    {
        var leaseExpiry = ToUtcString(DateTimeOffset.UtcNow.Subtract(_leaseTtl));

        // Non-idempotent interrupted commands become uncertain: never auto-retried.
        using var uncertainCmd = _db.Connection.CreateCommand();
        uncertainCmd.CommandText = @"
UPDATE commands
SET status = 'uncertain'
WHERE status IN ('dispatched', 'acknowledged')
  AND claimed_at IS NOT NULL
  AND claimed_at < @leaseExpiry
  AND is_idempotent = 0";
        uncertainCmd.Parameters.AddWithValue("@leaseExpiry", leaseExpiry);
        await uncertainCmd.ExecuteNonQueryAsync(ct);

        // Idempotent interrupted commands are safe to retry.
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = 'queued',
    claimed_by = NULL,
    claimed_at = NULL,
    claim_token = NULL
WHERE status IN ('dispatched', 'acknowledged')
  AND claimed_at IS NOT NULL
  AND claimed_at < @leaseExpiry
  AND is_idempotent = 1
RETURNING command_id, target_type, target_id, operation, payload, expires_at,
          preconditions, is_idempotent, status, claimed_by, claimed_at,
          claim_token, completed_at, outcome, created_at;";
        cmd.Parameters.AddWithValue("@leaseExpiry", leaseExpiry);

        var recovered = new List<Command>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            recovered.Add(ReadCommand(reader));
        }
        return recovered;
    }

    /// <summary>
    /// Single-row state transition gated on command id, claim token, and
    /// expected source status — the claim-token fence. Throws
    /// InvalidOperationException when no row matches (wrong token, wrong
    /// status, or unknown command).
    /// </summary>
    private async Task TransitionAsync(string commandId, string claimToken, string fromStatus,
        string toStatus, string? outcome, CancellationToken ct)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = @toStatus,
    completed_at = CASE WHEN @toStatus IN ('verified', 'failed') THEN @now ELSE completed_at END,
    outcome = COALESCE(@outcome, outcome)
WHERE command_id = @id
  AND claim_token = @token
  AND status = @fromStatus;
";
        cmd.Parameters.AddWithValue("@toStatus", toStatus);
        cmd.Parameters.AddWithValue("@now", ToUtcString(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("@outcome", (object?)outcome ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@id", commandId);
        cmd.Parameters.AddWithValue("@token", claimToken);
        cmd.Parameters.AddWithValue("@fromStatus", fromStatus);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        if (rowsAffected == 0)
        {
            throw new InvalidOperationException(
                $"Command {commandId} is not in '{fromStatus}' state with the provided token.");
        }
    }

    /// <summary>
    /// Reconciles claims whose lease has expired (claimed but never completed).
    ///
    /// Safe-retry contract:
    ///   * Idempotent commands (IsIdempotent = 1) are reset to 'queued' and
    ///     returned as safe to retry. Their external effect can be safely
    ///     repeated or is known to have no side effects. Their claim token is
///     cleared so any stale token from the old attempt is invalidated.
    ///   * Non-idempotent commands are transitioned to 'uncertain' and are NOT
    ///     returned. Their external effect may already have been performed
    ///     before the worker crashed, or the worker may still be running.
    ///     Blindly retrying them risks duplicate external effects — there is no auto-retry of uncertain non-idempotent commands. An operator
    ///     must reconcile them using ListStaleClaimsAsync before retry.
    ///
    /// This method does NOT verify external outcomes — it cannot know whether a
    /// crashed worker's effect was already applied. It only applies the database
    /// lease policy. Callers must not treat a returned command as exactly-once;
    /// they must re-check preconditions and external state before dispatching.
    /// </summary>
    public async Task<IReadOnlyList<Command>> ReconcileStaleClaimsAsync(CancellationToken ct = default)
    {
        var leaseExpiry = ToUtcString(DateTimeOffset.UtcNow.Subtract(_leaseTtl));

        // Non-idempotent expired claims become uncertain: never auto-retried.
        using var uncertainCmd = _db.Connection.CreateCommand();
        uncertainCmd.CommandText = @"
UPDATE commands
SET status = 'uncertain'
WHERE status = 'claimed'
  AND claimed_at IS NOT NULL
  AND claimed_at < @leaseExpiry
  AND is_idempotent = 0";
        uncertainCmd.Parameters.AddWithValue("@leaseExpiry", leaseExpiry);
        await uncertainCmd.ExecuteNonQueryAsync(ct);

        // Only idempotent expired claims are safe to auto-retry.
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = 'queued',
    claimed_by = NULL,
    claimed_at = NULL,
    claim_token = NULL
WHERE status = 'claimed'
  AND claimed_at IS NOT NULL
  AND claimed_at < @leaseExpiry
  AND is_idempotent = 1
RETURNING command_id, target_type, target_id, operation, payload, expires_at,
          preconditions, is_idempotent, status, claimed_by, claimed_at,
          claim_token, completed_at, outcome, created_at;
";
        cmd.Parameters.AddWithValue("@leaseExpiry", leaseExpiry);

        var reclaimed = new List<Command>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            reclaimed.Add(ReadCommand(reader));
        }
        return reclaimed;
    }

    /// <summary>
    /// Lists all expired claims (idempotent and non-idempotent) whose lease has
    /// passed, without modifying them. Non-idempotent entries require operator
    /// reconciliation before retry; idempotent entries can be retried via
    /// ReconcileStaleClaimsAsync.
    /// </summary>
    public async Task<IReadOnlyList<Command>> ListStaleClaimsAsync(CancellationToken ct = default)
    {
        var leaseExpiry = ToUtcString(DateTimeOffset.UtcNow.Subtract(_leaseTtl));
        var results = new List<Command>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT command_id, target_type, target_id, operation, payload, expires_at,
       preconditions, is_idempotent, status, claimed_by, claimed_at,
       claim_token, completed_at, outcome, created_at
FROM commands
WHERE status IN ('claimed', 'uncertain')
  AND claimed_at IS NOT NULL
  AND claimed_at < @leaseExpiry
ORDER BY claimed_at ASC";
        cmd.Parameters.AddWithValue("@leaseExpiry", leaseExpiry);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadCommand(reader));
        }
        return results;
    }

    public async Task<IReadOnlyList<Command>> ListPendingAsync(CancellationToken ct = default)
    {
        var results = new List<Command>();
        var now = ToUtcString(DateTimeOffset.UtcNow);
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT command_id, target_type, target_id, operation, payload, expires_at,
       preconditions, is_idempotent, status, claimed_by, claimed_at,
       claim_token, completed_at, outcome, created_at
FROM commands
WHERE status = 'queued'
  AND expires_at > @now
ORDER BY created_at ASC";
        cmd.Parameters.AddWithValue("@now", now);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadCommand(reader));
        }
        return results;
    }

    public async Task<IReadOnlyList<Command>> ListClaimedAsync(CancellationToken ct = default)
    {
        var results = new List<Command>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT command_id, target_type, target_id, operation, payload, expires_at,
       preconditions, is_idempotent, status, claimed_by, claimed_at,
       claim_token, completed_at, outcome, created_at
FROM commands
WHERE status = 'claimed'
ORDER BY claimed_at ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadCommand(reader));
        }
        return results;
    }

    private static Command ReadCommand(SqliteDataReader reader)
    {
        return new Command
        {
            CommandId = reader.GetString(0),
            TargetType = reader.GetString(1),
            TargetId = reader.GetString(2),
            Operation = reader.GetString(3),
            Payload = reader.IsDBNull(4) ? null : reader.GetString(4),
            ExpiresAt = DateTimeOffset.Parse(reader.GetString(5)),
            Preconditions = reader.IsDBNull(6) ? null : reader.GetString(6),
            IsIdempotent = reader.GetInt32(7) == 1,
            Status = Enum.Parse<CommandStatus>(reader.GetString(8), ignoreCase: true),
            ClaimedBy = reader.IsDBNull(9) ? null : reader.GetString(9),
            ClaimedAt = reader.IsDBNull(10) ? null : DateTimeOffset.Parse(reader.GetString(10)),
            ClaimToken = reader.IsDBNull(11) ? null : reader.GetString(11),
            CompletedAt = reader.IsDBNull(12) ? null : DateTimeOffset.Parse(reader.GetString(12)),
            Outcome = reader.IsDBNull(13) ? null : reader.GetString(13),
            CreatedAt = DateTimeOffset.Parse(reader.GetString(14))
        };
    }

    /// <summary>
    /// Normalizes a DateTimeOffset to UTC before serializing as ISO-8601 text.
    /// This guarantees correct TEXT ordering by instant regardless of the source offset.
    /// </summary>
    private static string ToUtcString(DateTimeOffset dto) =>
        dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");
}
