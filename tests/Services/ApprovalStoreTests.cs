using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class ApprovalStoreTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public ApprovalStoreTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Create_and_get_approval_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var id = await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-abc",
            RequestedBy = "employee-1",
            Description = "Run build",
            RiskEvidence = "low",
        });

        Assert.Equal("approval-1", id);

        var approval = await store.GetApprovalAsync("approval-1");
        Assert.NotNull(approval);
        Assert.Equal("task", approval.TargetType);
        Assert.Equal("task-1", approval.TargetId);
        Assert.Equal("sha-abc", approval.TargetRevisionFingerprint);
        Assert.Equal("employee-1", approval.RequestedBy);
    }

    [Fact]
    public async Task Get_unknown_approval_returns_null()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        var result = await store.GetApprovalAsync("does-not-exist");
        Assert.Null(result);
    }

    [Fact]
    public async Task Record_decision_and_get_decision_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-2",
            TargetType = "pr",
            TargetId = "pr-3",
            TargetRevisionFingerprint = "sha-123",
            RequestedBy = "employee-2",
        });

        var decision = await store.RecordDecisionAsync("approval-2", "the-boss",
            StampOutcome.Approved, "Looks good");

        var retrieved = await store.GetDecisionAsync("approval-2");
        Assert.NotNull(retrieved);
        Assert.Equal("the-boss", retrieved.Actor);
        Assert.Equal(StampOutcome.Approved, retrieved.Outcome);
        Assert.Equal("Looks good", retrieved.Comment);
    }

    [Fact]
    public async Task Stale_detection_works_on_newer_revision()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-3",
            TargetType = "task",
            TargetId = "task-9",
            TargetRevisionFingerprint = "sha-old",
            RequestedBy = "employee-3",
        });

        await Task.Delay(10);
        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-4",
            TargetType = "task",
            TargetId = "task-9",
            TargetRevisionFingerprint = "sha-new",
            RequestedBy = "employee-3",
        });

        var stale = await store.IsStaleAsync("approval-3");
        Assert.True(stale);
    }

    [Fact]
    public async Task Record_dispatch_status_updates_decision()
    {
        using var db = _fixture.CreateDatabase();
        var store = new ApprovalStore(db);

        await store.CreateApprovalAsync(new ApprovalRequest
        {
            ApprovalId = "approval-5",
            TargetType = "command",
            TargetId = "cmd-1",
            TargetRevisionFingerprint = "sha-x",
            RequestedBy = "employee-4",
        });
        await store.RecordDecisionAsync("approval-5", "the-boss", StampOutcome.Approved, null);

        await store.RecordDispatchStatusAsync("approval-5", "dispatched", "success");

        var decision = await store.GetDecisionAsync("approval-5");
        Assert.NotNull(decision);
        Assert.Equal("dispatched", decision.DispatchStatus);
        Assert.Equal("success", decision.VerifiedOutcome);
    }
}
