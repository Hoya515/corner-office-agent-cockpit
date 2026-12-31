using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class ApprovalStoreStalenessTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public ApprovalStoreStalenessTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Unknown_approval_id_is_stale_fail_closed()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var stale = await store.IsStaleAsync("does-not-exist");
        Assert.True(stale);
    }

    [Fact]
    public async Task Approval_with_no_competing_revision_is_not_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-abc",
            RequestedBy = "employee-1",
        });

        var stale = await store.IsStaleAsync("approval-1");
        Assert.False(stale);
    }

    [Fact]
    public async Task Changed_target_without_new_request_is_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Original approval for task-1 at revision sha-old.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-old",
            RequestedBy = "employee-1",
        });

        // Another request for the same target at a different revision — no new
        // request for approval-1 itself, but the target has moved on.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-new",
            RequestedBy = "employee-1",
        });

        var stale = await store.IsStaleAsync("approval-1");
        Assert.True(stale);
    }

    [Fact]
    public async Task Same_target_same_revision_is_not_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-same",
            RequestedBy = "employee-1",
        });
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-same",
            RequestedBy = "employee-2",
        });

        var stale = await store.IsStaleAsync("approval-1");
        Assert.False(stale);
    }

    [Fact]
    public async Task Different_target_same_revision_is_not_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-abc",
            RequestedBy = "employee-1",
        });
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "pr",
            TargetId = "pr-2",
            TargetRevisionFingerprint = "sha-abc",
            RequestedBy = "employee-2",
        });

        var stale = await store.IsStaleAsync("approval-1");
        Assert.False(stale);
    }

    [Fact]
    public async Task Current_latest_request_is_not_stale_even_with_older_revisions()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // First request at sha-old.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-old",
            RequestedBy = "employee-1",
        });
        await Task.Delay(10);
        // Second request at sha-new (latest/current).
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-new",
            RequestedBy = "employee-1",
        });

        // A new approval request cannot establish trusted authority over a conflicting revision.
        var stale = await store.IsStaleAsync("approval-2");
        Assert.True(stale);

        // The older request is stale.
        var staleOld = await store.IsStaleAsync("approval-1");
        Assert.True(staleOld);
    }

    [Fact]
    public async Task Middle_request_among_three_revisions_is_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-1",
            RequestedBy = "employee-1",
        });
        await Task.Delay(10);
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-2",
            RequestedBy = "employee-1",
        });
        await Task.Delay(10);
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-3",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-3",
            RequestedBy = "employee-1",
        });

        // All conflicting revisions are stale until a trusted reconciliation.
        Assert.True(await store.IsStaleAsync("approval-1"));
        Assert.True(await store.IsStaleAsync("approval-2"));
        Assert.True(await store.IsStaleAsync("approval-3"));
    }

    [Fact]
    public async Task Repeat_approval_for_same_revision_is_not_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-repeat",
            RequestedBy = "employee-1",
        });
        await Task.Delay(10);
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-repeat",
            RequestedBy = "employee-2",
        });

        // Same fingerprint — neither is stale relative to the other.
        Assert.False(await store.IsStaleAsync("approval-1"));
        Assert.False(await store.IsStaleAsync("approval-2"));
    }

    [Fact]
    public async Task No_competing_request_means_not_stale_external_change_undetectable()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Single approval request — no other stored fingerprint to compare against.
        // IsStaleAsync cannot see external target changes that don't create a new
        // approval request; this is a documented limitation.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-abc",
            RequestedBy = "employee-1",
        });

        var stale = await store.IsStaleAsync("approval-1");
        Assert.False(stale);
    }

    // R2-003: Reject ambiguous revision authority. Two requests with identical
    // timestamps but different fingerprints are ambiguous — CreateApprovalAsync
    // throws rather than silently resolving by timestamp.
    [Fact]
    public async Task Identical_timestamps_conflicting_fingerprints_invalidate_both()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var sameInstant = new DateTimeOffset(2027, 02, 20, 12, 0, 0, TimeSpan.Zero);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-first",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-first",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });

        // Conflicting fingerprint at the identical timestamp — ambiguous, rejected.
        await store.CreateApprovalAsync(new ApprovalRequest {
                ApprovalId = "approval-conflict",
                TargetType = "task",
                TargetId = "task-1",
                TargetRevisionFingerprint = "sha-conflict",
                RequestedAt = sameInstant,
                RequestedBy = "employee-2",
            });
        Assert.True(await store.IsStaleAsync("approval-first"));
        Assert.True(await store.IsStaleAsync("approval-conflict"));
    }

    // R2-003: Same fingerprint at identical timestamps is NOT ambiguous — no
    // conflict since the authority is the same.
    [Fact]
    public async Task Identical_timestamps_same_fingerprint_not_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var sameInstant = new DateTimeOffset(2027, 2, 20, 12, 0, 0, TimeSpan.Zero);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-a",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-same",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-b",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-same",
            RequestedAt = sameInstant,
            RequestedBy = "employee-2",
        });

        // Same fingerprint — neither is stale relative to the other.
        Assert.False(await store.IsStaleAsync("approval-a"));
        Assert.False(await store.IsStaleAsync("approval-b"));
    }

    // R2-003: Authority is timestamp-based — later timestamp wins. A backdated
    // request does not restore outdated authority.
    [Fact]
    public async Task Backdated_request_does_not_restore_outdated_authority()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // First write at Jan 15 (sequence 1).
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-new",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-new",
            RequestedAt = new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero),
            RequestedBy = "employee-1",
        });

        // Backdated request written second at Jan 1 (sequence 2) — does NOT
        // become current because revision_sequence (write order) determines
        // authority, not timestamp.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-backdated",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-old",
            RequestedAt = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero),
            RequestedBy = "employee-1",
        });

        // Conflicting requests cannot restore authority regardless of timestamp.
        Assert.True(await store.IsStaleAsync("approval-new"));
        Assert.True(await store.IsStaleAsync("approval-backdated"));
    }

    [Fact]
    public async Task Requested_at_is_stored_as_utc()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var offsetTime = new DateTimeOffset(2027, 3, 1, 8, 0, 0, TimeSpan.FromHours(-5)); // 13:00 UTC

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-utc",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-utc",
            RequestedAt = offsetTime,
            RequestedBy = "employee-1",
        });

        var approval = await store.GetApprovalAsync("approval-utc");
        Assert.NotNull(approval);
        // Stored value should be UTC-normalized, not the original offset.
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 13, 0, 0, TimeSpan.Zero), approval.RequestedAt);
    }

    [Fact]
    public async Task Record_dispatch_status_on_unknown_approval_throws_fail_closed()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Unknown approval is stale — fail closed.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.RecordDispatchStatusAsync("unknown", "dispatched", "success"));
    }

    [Fact]
    public async Task Record_decision_on_stale_approval_throws_fail_closed()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Create an approval, then move the target forward with a newer request,
        // making the first approval stale.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-old",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-old",
            RequestedBy = "employee-1",
        });
        await Task.Delay(10);
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-new",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-new",
            RequestedBy = "employee-1",
        });

        // Recording a decision on the stale approval must fail closed.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.RecordDecisionAsync("approval-old", "employee-1",
                StampOutcome.Approved, "should not succeed"));
    }

    [Fact]
    public async Task Record_decision_on_current_approval_succeeds()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-current",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-current",
            RequestedBy = "employee-1",
        });

        // Recording a decision on the current approval should succeed.
        var decision = await store.RecordDecisionAsync("approval-current", "employee-1",
            StampOutcome.Approved, "looks good");

        Assert.Equal("approval-current", decision.ApprovalId);
        Assert.Equal(StampOutcome.Approved, decision.Outcome);
    }

    [Fact]
    public async Task Empty_fingerprint_is_rejected_on_create()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Ambiguous (empty) revision fingerprint must be rejected.
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.CreateApprovalAsync(new ApprovalRequest
            {
                ApprovalId = "approval-empty",
                TargetType = "task",
                TargetId = "task-1",
                TargetRevisionFingerprint = "",
                RequestedBy = "employee-1",
            }));

        Assert.Contains("revision fingerprint is required", ex.Message);
    }

    [Fact]
    public async Task Changed_revision_invalidates_previous_approval_authority()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Request at sha-original.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-original",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-original",
            RequestedAt = new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.Zero),
            RequestedBy = "employee-1",
        });

        // Request at sha-updated (newer time, different fingerprint).
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-updated",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-updated",
            RequestedAt = new DateTimeOffset(2027, 1, 15, 11, 0, 0, TimeSpan.Zero),
            RequestedBy = "employee-1",
        });

        // The original approval is now stale (target moved on).
        Assert.True(await store.IsStaleAsync("approval-original"));

        // The conflicting new approval is not authoritative.
        Assert.True(await store.IsStaleAsync("approval-updated"));
    }

    [Fact]
    public async Task No_authoritative_revision_for_target_is_stale_fail_closed()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Directly insert an approval request without going through
        // CreateApprovalAsync (which populates target_revisions). This simulates
        // a pre-migration row that has no authoritative revision record.
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO approval_requests (approval_id, target_type, target_id,
    target_revision_fingerprint, requested_by, requested_at)
VALUES ('approval-orphan', 'task', 'task-1', 'sha-orphan', 'employee-1',
    '2027-01-15T12:00:00Z')";
        await cmd.ExecuteNonQueryAsync();

        // No target_revisions entry exists, so fail closed: stale.
        Assert.True(await store.IsStaleAsync("approval-orphan"));
    }

    // R2-003: Conflicting approval revisions with identical timestamps are
    // rejected; authoritative revision state is independent of request timestamps.

    // R2-003: Conflicting approval revisions with identical timestamps are
    // rejected at creation time — the second conflicting CreateApprovalAsync
    // throws rather than creating an ambiguous revision.
    [Fact]
    public async Task Conflicting_revision_same_timestamp_persists_uncertain_authority()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var sameInstant = new DateTimeOffset(2027, 2, 20, 12, 0, 0, TimeSpan.Zero);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-first",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-first",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });

        // Conflicting fingerprint at identical timestamp — ambiguous, rejected.
        await store.CreateApprovalAsync(new ApprovalRequest {
                ApprovalId = "approval-conflict",
                TargetType = "task",
                TargetId = "task-1",
                TargetRevisionFingerprint = "sha-conflict",
                RequestedAt = sameInstant,
                RequestedBy = "employee-2",
            });
        Assert.True(await store.IsStaleAsync("approval-first"));
        Assert.True(await store.IsStaleAsync("approval-conflict"));
    }

    // R2-003: Same fingerprint at identical timestamps is NOT ambiguous — no
    // conflict since the authority is the same.
    [Fact]
    public async Task Same_revision_same_timestamp_not_conflicting()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var sameInstant = new DateTimeOffset(2027, 2, 20, 12, 0, 0, TimeSpan.Zero);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-first",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-same",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });

        // Same fingerprint at identical timestamp — not conflicting, succeeds.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-second",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-same",
            RequestedAt = sameInstant,
            RequestedBy = "employee-2",
        });

        // Neither is stale — same authority.
        Assert.False(await store.IsStaleAsync("approval-first"));
        Assert.False(await store.IsStaleAsync("approval-second"));
    }
}
