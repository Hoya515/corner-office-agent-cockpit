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
