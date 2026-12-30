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

        // The current/latest request is not stale.
        var stale = await store.IsStaleAsync("approval-2");
        Assert.False(stale);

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

        // Only the latest (approval-3) is current; approval-1 and approval-2 are stale.
        Assert.True(await store.IsStaleAsync("approval-1"));
        Assert.True(await store.IsStaleAsync("approval-2"));
        Assert.False(await store.IsStaleAsync("approval-3"));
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

    [Fact]
    public async Task Mixed_offsets_sort_by_instant_not_lexical()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Same instant expressed with different offsets:
        //   2027-01-15T15:00:00-05:00 = 20:00 UTC (later)
        //   2027-01-15T20:00:00Z      = 20:00 UTC (same instant)
        // Use genuinely different instants to test ordering:
        //   2027-01-15T10:00:00-05:00 = 15:00 UTC (earlier)
        //   2027-01-15T14:00:00Z      = 14:00 UTC (later)
        // Lexically, "2027-01-15T14:..." > "2027-01-15T10:...", so without
        // UTC normalization the 14:00Z string would sort after the
        // 10:00-05:00 string — but 15:00 UTC is actually later.
        var earlierOffset = new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(-5)); // 15:00 UTC
        var laterZ = new DateTimeOffset(2027, 1, 15, 14, 0, 0, TimeSpan.Zero); // 14:00 UTC

        // Insert the "later lexical but earlier instant" first.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-lexical-later",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-lexical",
            RequestedAt = earlierOffset,
            RequestedBy = "employee-1",
        });
        await Task.Delay(5);
        // Insert the "earlier lexical but later instant" second.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-instant-later",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-instant",
            RequestedAt = laterZ,
            RequestedBy = "employee-1",
        });

        // Both are stored as UTC. 15:00 UTC > 14:00 UTC, so
        // approval-lexical-later (15:00 UTC) is the current revision.
        var staleLexical = await store.IsStaleAsync("approval-lexical-later");
        Assert.False(staleLexical, "The 15:00 UTC request is current, not stale.");

        var staleInstant = await store.IsStaleAsync("approval-instant-later");
        Assert.True(staleInstant, "The 14:00 UTC request is stale (earlier instant).");
    }

    [Fact]
    public async Task Equal_utc_timestamps_first_write_wins()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Same UTC instant for both requests — genuinely ambiguous chronology.
        // The first approval written becomes the authoritative current revision;
        // the upsert uses strict greater-than, so equal timestamps do not
        // overwrite.
        var sameInstant = new DateTimeOffset(2027, 02, 20, 12, 0, 0, TimeSpan.Zero);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-aaa",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-aaa",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-zzz",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-zzz",
            RequestedAt = sameInstant,
            RequestedBy = "employee-2",
        });

        // First write (approval-aaa) wins the tie; approval-zzz is stale.
        Assert.False(await store.IsStaleAsync("approval-aaa"));
        Assert.True(await store.IsStaleAsync("approval-zzz"));

        // DOCUMENTED LIMITATION: Two requests with the same instant but different
        // revisions are genuinely ambiguous; external coordination is needed to
        // disambiguate which is authoritative.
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
    public async Task Backdated_request_does_not_restore_outdated_authority()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // First request at sha-new (later time).
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-new",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-new",
            RequestedAt = new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero),
            RequestedBy = "employee-1",
        });

        // Backdated request at sha-old (earlier time) should NOT overwrite authority.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-backdated",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-old",
            RequestedAt = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero),
            RequestedBy = "employee-1",
        });

        // The backdated request itself is stale (its fingerprint != current).
        Assert.True(await store.IsStaleAsync("approval-backdated"));

        // The original request is still current (not stale).
        Assert.False(await store.IsStaleAsync("approval-new"));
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

        // The updated approval is current.
        Assert.False(await store.IsStaleAsync("approval-updated"));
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

    [Fact]
    public async Task Identical_timestamps_first_write_wins_second_is_stale()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var sameInstant = new DateTimeOffset(2027, 2, 20, 12, 0, 0, TimeSpan.Zero);

        // First write at this instant becomes authoritative.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-first",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-first",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });

        // Conflicting revision at the identical timestamp — must NOT overwrite.
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-conflict",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-conflict",
            RequestedAt = sameInstant,
            RequestedBy = "employee-2",
        });

        // First write remains authoritative.
        Assert.False(await store.IsStaleAsync("approval-first"));

        // Conflicting revision is stale (fingerprint != current).
        Assert.True(await store.IsStaleAsync("approval-conflict"));
    }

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

    [Fact]
    public async Task Record_decision_on_conflicting_revision_same_timestamp_denied()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var sameInstant = new DateTimeOffset(2027, 2, 20, 12, 0, 0, TimeSpan.Zero);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-current",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-current",
            RequestedAt = sameInstant,
            RequestedBy = "employee-1",
        });
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-stale",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-stale",
            RequestedAt = sameInstant,
            RequestedBy = "employee-2",
        });

        // The stale approval (conflicting revision, same timestamp) cannot be
        // stamped — fail closed.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.RecordDecisionAsync("approval-stale", "employee-1",
                StampOutcome.Approved, "should not succeed"));
    }
}
