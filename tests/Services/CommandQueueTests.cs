using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class CommandQueueTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public CommandQueueTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Enqueue_and_claim_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        var id = await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            Payload = "{\"arg\":1}",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            Preconditions = "head=abc",
            IsIdempotent = true,
        });

        Assert.Equal("cmd-1", id);

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        Assert.Equal("cmd-1", command.CommandId);
        Assert.Equal("task", command.TargetType);
        Assert.Equal("start", command.Operation);
        Assert.True(command.IsIdempotent);
        Assert.Equal("claimed", command.Status);
        Assert.Equal("worker-1", command.ClaimedBy);
    }

    [Fact]
    public async Task Concurrent_claims_receive_different_commands()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-a",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });
        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-b",
            TargetType = "task",
            TargetId = "task-2",
            Operation = "stop",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        var first = await queue.ClaimNextDueAsync("worker-1");
        var second = await queue.ClaimNextDueAsync("worker-2");

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first!.CommandId, second!.CommandId);
    }

    [Fact]
    public async Task Claimed_command_is_not_reclaimed_by_another_worker()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        var first = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(first);

        // Same command should not be claimable by another worker while claimed.
        var second = await queue.ClaimNextDueAsync("worker-2");
        Assert.Null(second);
    }

    [Fact]
    public async Task Complete_with_worker_record_outcome()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        Assert.NotNull(command.ClaimToken);

        await queue.CompleteAsync("cmd-1", command.ClaimToken, "success");

        var remaining = await queue.ClaimNextDueAsync("worker-1");
        Assert.Null(remaining);
    }

    [Fact]
    public async Task Complete_with_valid_token_succeeds()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        Assert.NotNull(command.ClaimToken);

        await queue.CompleteAsync("cmd-1", command.ClaimToken, "success");

        var remaining = await queue.ClaimNextDueAsync("worker-1");
        Assert.Null(remaining);
    }

    [Fact]
    public async Task Complete_with_wrong_token_throws()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.CompleteAsync("cmd-1", "wrong-token", "success"));
        Assert.Contains("not claimed with the provided token", ex.Message);
    }

    [Fact]
    public async Task Dequeue_returns_null_when_no_pending_commands()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.Null(command);
    }

    [Fact]
    public async Task Expired_commands_are_not_claimed()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-expired",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5),
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.Null(command);
    }

    [Fact]
    public async Task Reconcile_stale_claims_resets_to_pending()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        Assert.Equal("claimed", command.Status);

        // Wait for the lease to expire.
        await Task.Delay(150);

        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);
        Assert.Equal("cmd-1", reclaimed[0].CommandId);
        Assert.Equal("pending", reclaimed[0].Status);

        // The command should now be claimable again.
        var again = await queue.ClaimNextDueAsync("worker-2");
        Assert.NotNull(again);
        Assert.Equal("cmd-1", again.CommandId);
    }

    [Fact]
    public async Task List_pending_returns_all_non_expired_unclaimed()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-a",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });
        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-b",
            TargetType = "task",
            TargetId = "task-2",
            Operation = "stop",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        });

        var pending = await queue.ListPendingAsync();
        Assert.Single(pending);
        Assert.Equal("cmd-a", pending[0].CommandId);
    }
}
