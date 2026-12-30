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
        @preconditions, @isIdempotent, 'pending', NULL, @createdAt)";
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
    WHERE status = 'pending'
      AND expires_at > @now
    ORDER BY created_at ASC
    LIMIT 1
)
  AND status = 'pending';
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
    /// Marks a claimed command as completed or failed and records the outcome.
    /// Only the worker holding the current claim may complete it, and only with
    /// the claim token returned by ClaimNextDueAsync for that attempt.
    /// Throws if the command is not claimed, the token does not match, or the
    /// command is no longer claimed (e.g. its lease expired and it was
    /// reclaimed with a different token).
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
        var status = string.IsNullOrEmpty(outcome) ? "failed" : "completed";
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
    /// Reconciles claims whose lease has expired (claimed but never completed).
    ///
    /// Safe-retry contract:
    ///   * Idempotent commands (IsIdempotent = 1) are reset to 'pending' and
    ///     returned as safe to retry. Their external effect can be safely
    ///     repeated or is known to have no side effects. Their claim token is
///     cleared so any stale token from the old attempt is invalidated.
    ///   * Non-idempotent commands are LEFT in 'claimed' status and are NOT
    ///     returned. Their external effect may already have been performed
    ///     before the worker crashed, or the worker may still be running.
    ///     Blindly retrying them risks duplicate external effects. An operator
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

        // Only idempotent expired claims are safe to auto-retry.
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE commands
SET status = 'pending',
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
WHERE status = 'claimed'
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
WHERE status = 'pending'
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
            Status = reader.GetString(8),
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
