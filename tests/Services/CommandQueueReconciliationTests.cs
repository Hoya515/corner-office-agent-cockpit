using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class CommandQueueReconciliationTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public CommandQueueReconciliationTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Idempotent_expired_claim_is_reset_to_pending_and_returned()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-idem",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "read",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        var claimed = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claimed);
        Assert.Equal("claimed", claimed.Status);

        // Lease expires.
        await Task.Delay(150);

        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);
        Assert.Equal("cmd-idem", reclaimed[0].CommandId);
        Assert.True(reclaimed[0].IsIdempotent);
        Assert.Equal("pending", reclaimed[0].Status);

        // Safe to reclaim.
        var again = await queue.ClaimNextDueAsync("worker-2");
        Assert.NotNull(again);
        Assert.Equal("cmd-idem", again.CommandId);
    }

    [Fact]
    public async Task Non_idempotent_expired_claim_is_NOT_reset_blindly()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-nonidem",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "delete",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        var claimed = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claimed);
        Assert.False(claimed.IsIdempotent);

        // Lease expires — but the external effect may already have been performed.
        await Task.Delay(150);

        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Empty(reclaimed); // non-idempotent not auto-retried

        // The command is still claimed — not available for new claim.
        var again = await queue.ClaimNextDueAsync("worker-2");
        Assert.Null(again);

        // But it's visible via ListStaleClaimsAsync for operator review.
        var stale = await queue.ListStaleClaimsAsync();
        Assert.Single(stale);
        Assert.Equal("cmd-nonidem", stale[0].CommandId);
        Assert.False(stale[0].IsIdempotent);
        Assert.Equal("claimed", stale[0].Status);
    }

    [Fact]
    public async Task Stale_completion_after_lease_expiry_throws()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-stale",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "update",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        var claimed = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claimed);

        // Lease expires and the command is reclaimed by a new worker.
        await Task.Delay(150);
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);

        var claimedByWorker2 = await queue.ClaimNextDueAsync("worker-2");
        Assert.NotNull(claimedByWorker2);

        // The original (stale) worker's complete should throw — it no longer holds the claim.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-stale", "worker-1", "success"));
        Assert.Contains("not claimed by worker worker-1", ex.Message);
    }

    [Fact]
    public async Task Slow_worker_past_lease_cannot_complete_after_reclaim()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(50));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-slow",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        var claimedByWorker1 = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claimedByWorker1);

        // Worker 1 is slow; lease expires (50ms TTL, wait 200ms).
        await Task.Delay(200);

        // Reconcile should reset the idempotent claim.
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);

        // Worker 2 claims the reset command.
        var claimedByWorker2 = await queue.ClaimNextDueAsync("worker-2");
        Assert.NotNull(claimedByWorker2);
        Assert.NotEqual(claimedByWorker1.ClaimedBy, claimedByWorker2.ClaimedBy);

        // Worker 1's stale completion attempt is rejected — it no longer holds the claim.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-slow", "worker-1", "success"));

        // Worker 2 can complete successfully.
        await queue.CompleteAsync("cmd-slow", "worker-2", "success");
    }

    [Fact]
    public async Task Concurrent_claims_never_return_same_command()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-only",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        var c1 = await queue.ClaimNextDueAsync("worker-1");
        var c2 = await queue.ClaimNextDueAsync("worker-2");

        Assert.NotNull(c1);
        Assert.Null(c2); // only one command, second worker gets nothing
    }

    [Fact]
    public async Task List_stale_claims_does_not_modify_status()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-list",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        await queue.ClaimNextDueAsync("worker-1");
        await Task.Delay(150);

        // ListStaleClaimsAsync should not change the status.
        var stale = await queue.ListStaleClaimsAsync();
        Assert.Single(stale);
        Assert.Equal("claimed", stale[0].Status);

        // ReconcileStaleClaimsAsync should NOT reset the non-idempotent one.
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Empty(reclaimed);

        // Still not claimable.
        var claim = await queue.ClaimNextDueAsync("worker-2");
        Assert.Null(claim);
    }
}
