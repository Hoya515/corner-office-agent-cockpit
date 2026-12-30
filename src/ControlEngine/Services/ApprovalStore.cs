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
/// </summary>
public sealed class ApprovalStore : IApprovalStore
{
    private readonly OfficeDatabase _db;

    public ApprovalStore(OfficeDatabase db) => _db = db;

    public async Task<string> CreateApprovalAsync(ApprovalRequest request,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(request.ApprovalId) ? Guid.NewGuid().ToString("N") : request.ApprovalId;

        using var cmd = _db.Connection.CreateCommand();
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
        // Normalize to UTC before storing so that lexical TEXT ordering of
        // requested_at matches instant ordering. Caller-supplied offsets are
        // not trusted for chronology.
        cmd.Parameters.AddWithValue("@requestedAt", ToUtcString(request.RequestedAt));

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Normalizes a DateTimeOffset to UTC before serializing as ISO-8601 text.
    /// This guarantees correct TEXT ordering by instant regardless of the source offset.
    /// </summary>
    private static string ToUtcString(DateTimeOffset dto) =>
        dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");

    public async Task<Decision> RecordDecisionAsync(string approvalId, string actor,
        StampOutcome outcome, string? comment, CancellationToken ct = default)
    {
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

        // The authoritative current revision for a target is the fingerprint of
        // the LATEST request (by requested_at) for that target. An approval is
        // stale only if its fingerprint differs from the current one. This
        // avoids marking every historical request stale when multiple revisions
        // exist — only requests whose fingerprint is not the current one are
        // stale.
        //
        // Ordering semantics:
        //   * requested_at is stored as UTC-normalized ISO-8601 text (see
        //     CreateApprovalAsync), so lexical TEXT ordering matches instant
        //     ordering regardless of the caller's original offset.
        //   * approval_id DESC is only a tie-breaker for requests that share
        //     the exact same UTC instant. It does NOT establish revision order
        //     — two requests with the same instant but different revisions are
        //     genuinely ambiguous, and the tie-breaker picks one arbitrarily.
        //   * Existing stored rows written before this normalization may carry
        //     non-UTC requested_at values; IsStaleAsync cannot repair them.
        //
        // LIMITATION: this compares against stored approval-request fingerprints.
        // If the external target changes without a new approval request being
        // created (e.g. a PR gets a new commit), IsStaleAsync cannot detect it.
        // Dispatch must validate the external target state independently before
        // acting. See Program.cs — per-install authorization and control
        // endpoints are not yet enabled (Phase 1).
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT target_revision_fingerprint
FROM approval_requests
WHERE target_type = @targetType
  AND target_id = @targetId
ORDER BY requested_at DESC, approval_id DESC
LIMIT 1";
        cmd.Parameters.AddWithValue("@targetType", approval.TargetType);
        cmd.Parameters.AddWithValue("@targetId", approval.TargetId);

        var currentFingerprint = (string?)await cmd.ExecuteScalarAsync(ct);
        if (currentFingerprint is null)
            return true; // no current revision found — fail closed

        return !string.Equals(approval.TargetRevisionFingerprint, currentFingerprint,
            StringComparison.Ordinal);
    }

    public async Task RecordDispatchStatusAsync(string approvalId, string status,
        string? verifiedOutcome, CancellationToken ct = default)
    {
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
}
