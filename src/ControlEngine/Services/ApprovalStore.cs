namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Durable, append-only store for approval requests and boss stamp decisions.
/// Decisions are recorded separately from dispatch, acknowledgement, and verified outcome.
/// Disconnected, expired, ambiguous, or stale high-risk approvals fail closed.
///
/// Approval requests are recorded independently of revision evidence. A server
/// sequence provides write ordering, but conflicting fingerprints invalidate
/// authority until a trusted reconciliation mechanism is available.
///
/// </summary>
public sealed class ApprovalStore : IApprovalStore
{
    private readonly OfficeDatabase _db;

    public ApprovalStore(OfficeDatabase db) => _db = db;

    public async Task<string> CreateApprovalAsync(ApprovalRequest request,
        CancellationToken ct = default)
    {
        // Reject ambiguous (empty) revision fingerprints.
        if (string.IsNullOrWhiteSpace(request.TargetRevisionFingerprint))
        {
            throw new ArgumentException(
                "Target revision fingerprint is required; ambiguous revision information is not allowed.",
                nameof(request.TargetRevisionFingerprint));
        }

        var id = string.IsNullOrEmpty(request.ApprovalId) ? Guid.NewGuid().ToString("N") : request.ApprovalId;

        using var tx = _db.Connection.BeginTransaction();
        try
        {
            // Insert the approval request.
            using var cmd = _db.Connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
INSERT INTO approval_requests
    (approval_id, target_type, target_id, target_revision_fingerprint,
     requested_by, description, risk_evidence, requested_at)
VALUES (@id, @targetType, @targetId, @targetRevisionFingerprint,
        @requestedBy, @description, @riskEvidence, @requestedAt)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@targetType", request.TargetType);
            cmd.Parameters.AddWithValue("@targetId", request.TargetId);
            cmd.Parameters.AddWithValue("@targetRevisionFingerprint", request.TargetRevisionFingerprint);
            cmd.Parameters.AddWithValue("@requestedBy", string.IsNullOrEmpty(request.RequestedBy) ? (object)DBNull.Value : request.RequestedBy);
            cmd.Parameters.AddWithValue("@description", (object?)request.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@riskEvidence", (object?)request.RiskEvidence ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@requestedAt", ToUtcString(request.RequestedAt));
            await cmd.ExecuteNonQueryAsync(ct);

            // Determine the next revision_sequence for this target (server-assigned
            // write order — establishes authoritative revision state independently
            // of caller-provided timestamps which can be forged or backdated).
            using var seqCmd = _db.Connection.CreateCommand();
            seqCmd.Transaction = tx;
            seqCmd.CommandText = @"
SELECT COALESCE(MAX(revision_sequence), 0) + 1
FROM target_revisions
WHERE target_type = @targetType AND target_id = @targetId";
            seqCmd.Parameters.AddWithValue("@targetType", request.TargetType);
            seqCmd.Parameters.AddWithValue("@targetId", request.TargetId);
            var nextSequence = Convert.ToInt64(await seqCmd.ExecuteScalarAsync(ct));

            // R2-003: Read existing revision for this target. Authority is based
            // on revision_sequence (server-assigned write order), not caller
            // timestamps. Conflicting revision evidence (different
            // fingerprint) invalidates authority until reconciled.
            string? existingFingerprint = null;
            string? existingAuthorityState = null;
            using var existingCmd = _db.Connection.CreateCommand();
            existingCmd.Transaction = tx;
            existingCmd.CommandText = @"
SELECT current_revision_fingerprint, authority_state
FROM target_revisions
WHERE target_type = @targetType AND target_id = @targetId";
            existingCmd.Parameters.AddWithValue("@targetType", request.TargetType);
            existingCmd.Parameters.AddWithValue("@targetId", request.TargetId);
            using var existingReader = await existingCmd.ExecuteReaderAsync(ct);
            if (await existingReader.ReadAsync(ct))
            {
                existingFingerprint = existingReader.GetString(0);
                
                existingAuthorityState = existingReader.IsDBNull(1)
                    ? "confirmed"
                    : existingReader.GetString(1);
            }

            // An approval request is not a trusted observation of a target revision.
            // Any conflicting fingerprint invalidates authority until a trusted
            // reconciliation mechanism is implemented; caller timestamps cannot decide it.
            var requestedAtUtc = ToUtcString(request.RequestedAt);
            var hasConflict = existingFingerprint is not null &&
                !string.Equals(existingFingerprint, request.TargetRevisionFingerprint,
                    StringComparison.Ordinal);
            var authorityState = existingAuthorityState == "uncertain" || hasConflict
                ? "uncertain"
                : "confirmed";
            await existingReader.DisposeAsync();

            // Update the authoritative target revision based on revision_sequence
            // (server-assigned write order), not caller-provided timestamps.
            // Later sequence wins; conflicting fingerprints set authority to
            // 'uncertain' until reconciled.
            using var upsertCmd = _db.Connection.CreateCommand();
            upsertCmd.Transaction = tx;
            upsertCmd.CommandText = @"
INSERT INTO target_revisions (target_type, target_id, current_revision_fingerprint, updated_at, revision_sequence, authority_state)
VALUES (@targetType, @targetId, @targetRevisionFingerprint, @requestedAt, @revisionSequence, @authorityState)
ON CONFLICT(target_type, target_id) DO UPDATE SET
    current_revision_fingerprint = @targetRevisionFingerprint,
    updated_at = @requestedAt,
    revision_sequence = @revisionSequence,
    authority_state = @authorityState
WHERE excluded.revision_sequence > target_revisions.revision_sequence";
            upsertCmd.Parameters.AddWithValue("@targetType", request.TargetType);
            upsertCmd.Parameters.AddWithValue("@targetId", request.TargetId);
            upsertCmd.Parameters.AddWithValue("@targetRevisionFingerprint", request.TargetRevisionFingerprint);
            upsertCmd.Parameters.AddWithValue("@requestedAt", ToUtcString(request.RequestedAt));
            upsertCmd.Parameters.AddWithValue("@revisionSequence", nextSequence);
            upsertCmd.Parameters.AddWithValue("@authorityState", authorityState);
            await upsertCmd.ExecuteNonQueryAsync(ct);

            tx.Commit();
            return id;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task<Decision> RecordDecisionAsync(string approvalId, string actor,
        StampOutcome outcome, string? comment, CancellationToken ct = default)
    {
        // Fail closed: a boss cannot stamp a stale or unknown approval.
        if (await IsStaleAsync(approvalId, ct))
        {
            throw new InvalidOperationException(
                $"Approval {approvalId} is stale or unknown; decision rejected.");
        }

        var id = Guid.NewGuid().ToString("N");

        using var tx = _db.Connection.BeginTransaction();
        try
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
INSERT INTO decisions
    (decision_id, approval_id, actor, outcome, comment, decided_at)
VALUES (@id, @approvalId, @actor, @outcome, @comment, @decidedAt)";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@approvalId", approvalId);
            cmd.Parameters.AddWithValue("@actor", actor);
            cmd.Parameters.AddWithValue("@outcome", (int)outcome);
            cmd.Parameters.AddWithValue("@comment", (object?)comment ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@decidedAt", DateTimeOffset.UtcNow.ToString("o"));

            await cmd.ExecuteNonQueryAsync(ct);

            var decision = new Decision
            {
                DecisionId = id,
                ApprovalId = approvalId,
                Actor = actor,
                Outcome = outcome,
                Comment = comment,
                DecidedAt = DateTimeOffset.UtcNow
            };

            tx.Commit();
            return decision;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task<ApprovalRequest?> GetApprovalAsync(string approvalId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT approval_id, target_type, target_id, target_revision_fingerprint,
       requested_by, description, risk_evidence, requested_at
FROM approval_requests
WHERE approval_id = @id";
        cmd.Parameters.AddWithValue("@id", approvalId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return new ApprovalRequest
        {
            ApprovalId = reader.GetString(0),
            TargetType = reader.GetString(1),
            TargetId = reader.GetString(2),
            TargetRevisionFingerprint = reader.GetString(3),
            RequestedBy = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
            Description = reader.IsDBNull(5) ? null : reader.GetString(5),
            RiskEvidence = reader.IsDBNull(6) ? null : reader.GetString(6),
            RequestedAt = DateTimeOffset.Parse(reader.GetString(7))
        };
    }

    public async Task<Decision?> GetDecisionAsync(string approvalId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT decision_id, approval_id, actor, outcome, comment, decided_at,
       dispatch_status, verified_outcome
FROM decisions
WHERE approval_id = @id";
        cmd.Parameters.AddWithValue("@id", approvalId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return new Decision
        {
            DecisionId = reader.GetString(0),
            ApprovalId = reader.GetString(1),
            Actor = reader.GetString(2),
            Outcome = (StampOutcome)reader.GetInt32(3),
            Comment = reader.IsDBNull(4) ? null : reader.GetString(4),
            DecidedAt = DateTimeOffset.Parse(reader.GetString(5)),
            DispatchStatus = reader.IsDBNull(6) ? null : reader.GetString(6),
            VerifiedOutcome = reader.IsDBNull(7) ? null : reader.GetString(7)
        };
    }

    public async Task<IReadOnlyList<Decision>> ListDecisionsAsync(string? targetType = null,
        string? targetId = null, CancellationToken ct = default)
    {
        var sql = @"
SELECT d.decision_id, d.approval_id, d.actor, d.outcome, d.comment, d.decided_at,
       d.dispatch_status, d.verified_outcome,
       a.target_type, a.target_id
FROM decisions d
JOIN approval_requests a ON a.approval_id = d.approval_id
WHERE 1=1";
        var conditions = new List<string>();
        if (!string.IsNullOrEmpty(targetType))
            conditions.Add("a.target_type = @targetType");
        if (!string.IsNullOrEmpty(targetId))
            conditions.Add("a.target_id = @targetId");
        if (conditions.Count > 0)
            sql += " AND " + string.Join(" AND ", conditions);
        sql += " ORDER BY d.decided_at DESC";

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = sql;
        if (!string.IsNullOrEmpty(targetType))
            cmd.Parameters.AddWithValue("@targetType", targetType);
        if (!string.IsNullOrEmpty(targetId))
            cmd.Parameters.AddWithValue("@targetId", targetId);

        var results = new List<Decision>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(new Decision
            {
                DecisionId = reader.GetString(0),
                ApprovalId = reader.GetString(1),
                Actor = reader.GetString(2),
                Outcome = (StampOutcome)reader.GetInt32(3),
                Comment = reader.IsDBNull(4) ? null : reader.GetString(4),
                DecidedAt = DateTimeOffset.Parse(reader.GetString(5)),
                DispatchStatus = reader.IsDBNull(6) ? null : reader.GetString(6),
                VerifiedOutcome = reader.IsDBNull(7) ? null : reader.GetString(7)
            });
        }
        return results;
    }

    public async Task<bool> IsStaleAsync(string approvalId,
        CancellationToken ct = default)
    {
        // Fail closed: an unknown approval ID is treated as stale so that no
        // dispatch acts on a nonexistent request.
        var approval = await GetApprovalAsync(approvalId, ct);
        if (approval is null)
            return true;

        // Reject ambiguous (empty) revision fingerprints.
        if (string.IsNullOrWhiteSpace(approval.TargetRevisionFingerprint))
            return true;

        // Get the authoritative current revision fingerprint and authority state
        // for this target. Authority is based on revision_sequence (write order),
        // not caller-provided timestamps.
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT current_revision_fingerprint, authority_state
FROM target_revisions
WHERE target_type = @targetType AND target_id = @targetId
ORDER BY revision_sequence DESC
LIMIT 1";
        cmd.Parameters.AddWithValue("@targetType", approval.TargetType);
        cmd.Parameters.AddWithValue("@targetId", approval.TargetId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            // No authoritative revision recorded for this target. The approval
            // cannot be confirmed as current; fail closed.
            return true;
        }

        var currentFingerprint = reader.GetString(0);
        var authorityState = reader.IsDBNull(1) ? "uncertain" : reader.GetString(1);

        // R2-003: Conflicting revision evidence invalidates authority until
        // reconciled. Fail closed — no approval acts on an uncertain target.
        if (!string.Equals(authorityState, "confirmed", StringComparison.Ordinal))
        {
            return true;
        }

        // The approval is stale only if its fingerprint differs from the
        // authoritative current revision.
        return !string.Equals(approval.TargetRevisionFingerprint, currentFingerprint,
            StringComparison.Ordinal);
    }

    public async Task RecordDispatchStatusAsync(string approvalId, string status,
        string? verifiedOutcome, CancellationToken ct = default)
    {
        // Fail closed: dispatch status cannot be recorded for a stale or
        // unknown approval.
        if (await IsStaleAsync(approvalId, ct))
        {
            throw new InvalidOperationException(
                $"Approval {approvalId} is stale or unknown; dispatch status rejected.");
        }

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE decisions
SET dispatch_status = @status, verified_outcome = @verifiedOutcome
WHERE approval_id = @id";
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@verifiedOutcome", (object?)verifiedOutcome ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@id", approvalId);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Normalizes a DateTimeOffset to UTC before serializing as ISO-8601 text.
    /// This guarantees correct TEXT ordering by instant regardless of the source offset.
    /// </summary>
    private static string ToUtcString(DateTimeOffset dto) =>
        dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");
}
