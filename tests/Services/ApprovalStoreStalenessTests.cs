using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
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
    public async Task Equal_utc_timestamps_use_approval_id_tie_breaker()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Same UTC instant for both requests — genuinely ambiguous chronology.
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

        // approval_id DESC tie-breaker makes "approval-zzz" the current one.
        // approval-aaa is stale because its fingerprint differs from current.
        Assert.True(await store.IsStaleAsync("approval-aaa"));
        Assert.False(await store.IsStaleAsync("approval-zzz"));

        // DOCUMENTED LIMITATION: the approval_id tie-breaker does not establish
        // revision order. Two requests with the same instant but different
        // revisions are genuinely ambiguous; external coordination is needed
        // to disambiguate.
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
    public async Task Record_dispatch_status_on_unknown_approval_is_no_op()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        // Should not throw; unknown approval simply has no decision to update.
        await store.RecordDispatchStatusAsync("unknown", "dispatched", "success");

        var decision = await store.GetDecisionAsync("unknown");
        Assert.Null(decision);
    }
}
