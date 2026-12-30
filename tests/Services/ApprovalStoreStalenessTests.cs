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
