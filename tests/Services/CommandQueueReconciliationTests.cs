using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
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
        Assert.Equal(CommandStatus.Claimed, claimed.Status);

        // Lease expires.
        await Task.Delay(150);

        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);
        Assert.Equal("cmd-idem", reclaimed[0].CommandId);
        Assert.True(reclaimed[0].IsIdempotent);
        Assert.Equal(CommandStatus.Queued, reclaimed[0].Status);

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
        Assert.Equal(CommandStatus.Uncertain, stale[0].Status);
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
            queue.CompleteAsync("cmd-stale", "stale-token", CommandExecutionResult.Success, "success"));
        Assert.Contains("not claimed with the provided token", ex.Message);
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

        // Worker 1's stale completion attempt is rejected — its old token no longer matches.
        var token1 = claimedByWorker1.ClaimToken!;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-slow", token1, CommandExecutionResult.Success, "success"));

        // Worker 2 can complete successfully with its own token.
        var token2 = claimedByWorker2.ClaimToken!;
        await queue.CompleteAsync("cmd-slow", token2, CommandExecutionResult.Success, "success");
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
    public async Task Stale_completion_after_reclaim_same_worker_throws()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(50));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-fence",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        // First claim by worker-1 — gets token T1.
        var claim1 = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claim1);
        Assert.NotNull(claim1.ClaimToken);
        var token1 = claim1.ClaimToken;

        // Lease expires.
        await Task.Delay(200);

        // Reconcile resets the idempotent claim and clears its token.
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);

        // Same worker ID reclaims — gets a NEW token T2.
        var claim2 = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claim2);
        Assert.NotNull(claim2.ClaimToken);
        var token2 = claim2.ClaimToken!;
        Assert.NotEqual(token1, token2);

        // The old attempt's token T1 no longer matches — stale completion throws.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-fence", token1, CommandExecutionResult.Success, "success"));
        Assert.Contains("not claimed with the provided token", ex.Message);

        // The new token T2 completes successfully.
        await queue.CompleteAsync("cmd-fence", token2, CommandExecutionResult.Success, "success");
    }

    [Fact]
    public async Task Stale_completion_after_reclaim_different_worker_throws()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(50));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-fence-2",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        // Worker-1 claims — gets token T1.
        var claim1 = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claim1);
        Assert.NotNull(claim1.ClaimToken);
        var token1 = claim1.ClaimToken!;

        // Lease expires, reconcile resets, worker-2 claims — gets token T2.
        await Task.Delay(200);
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);

        var claim2 = await queue.ClaimNextDueAsync("worker-2");
        Assert.NotNull(claim2);
        Assert.NotNull(claim2.ClaimToken);
        var token2 = claim2.ClaimToken!;
        Assert.NotEqual(token1, token2);

        // Worker-1's old token T1 cannot complete worker-2's claim.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-fence-2", token1, CommandExecutionResult.Success, "success"));
        Assert.Contains("not claimed with the provided token", ex.Message);

        // Worker-2's token T2 completes successfully.
        await queue.CompleteAsync("cmd-fence-2", token2, CommandExecutionResult.Success, "success");
    }

    [Fact]
    public async Task Claim_token_changes_on_every_reclaim()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(50));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-token",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        var claim1 = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claim1);
        var token1 = claim1.ClaimToken;

        await Task.Delay(200);
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);

        var claim2 = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claim2);
        var token2 = claim2.ClaimToken;

        Assert.NotNull(token1);
        Assert.NotNull(token2);
        Assert.NotEqual(token1, token2);

        // Old token invalid, new token valid.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-token", token1, CommandExecutionResult.Success, "success"));
        await queue.CompleteAsync("cmd-token", token2, CommandExecutionResult.Success, "success");
    }

    [Fact]
    public async Task Non_idempotent_claim_not_reset_after_lease_expiry()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(50));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-nonidem-fence",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "delete",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        var claim = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(claim);
        Assert.False(claim.IsIdempotent);

        // Lease expires — non-idempotent claim is NOT reset.
        await Task.Delay(200);
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Empty(reclaimed);

        // Still not claimable by another worker.
        var again = await queue.ClaimNextDueAsync("worker-2");
        Assert.Null(again);

        // Visible via ListStaleClaimsAsync for operator review.
        var stale = await queue.ListStaleClaimsAsync();
        Assert.Single(stale);
        Assert.Equal("cmd-nonidem-fence", stale[0].CommandId);
        Assert.False(stale[0].IsIdempotent);
        Assert.Equal(CommandStatus.Uncertain, stale[0].Status);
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
        Assert.Equal(CommandStatus.Claimed, stale[0].Status);

        // ReconcileStaleClaimsAsync should NOT reset the non-idempotent one.
        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Empty(reclaimed);

        // Still not claimable.
        var claim = await queue.ClaimNextDueAsync("worker-2");
        Assert.Null(claim);
    }
}
