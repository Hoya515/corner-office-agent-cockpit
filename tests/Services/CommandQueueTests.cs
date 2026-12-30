using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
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
        Assert.Equal(CommandStatus.Claimed, command.Status);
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

        await queue.CompleteAsync("cmd-1", command.ClaimToken, CommandExecutionResult.Success, "success");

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

        await queue.CompleteAsync("cmd-1", command.ClaimToken, CommandExecutionResult.Success, "success");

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
            queue.CompleteAsync("cmd-1", "wrong-token", CommandExecutionResult.Success, "success"));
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
        Assert.Equal(CommandStatus.Claimed, command.Status);

        // Wait for the lease to expire.
        await Task.Delay(150);

        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Single(reclaimed);
        Assert.Equal("cmd-1", reclaimed[0].CommandId);
        Assert.Equal(CommandStatus.Queued, reclaimed[0].Status);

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

    private static async Task<CommandStatus> StatusOf(OfficeDatabase db, string commandId)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT status FROM commands WHERE command_id = @id";
        cmd.Parameters.AddWithValue("@id", commandId);
        var value = await cmd.ExecuteScalarAsync();
        return Enum.Parse<CommandStatus>(value as string ?? string.Empty, ignoreCase: true);
    }

    [Fact]
    public async Task Complete_with_success_becomes_verified()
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
        await queue.CompleteAsync("cmd-1", command!.ClaimToken!, CommandExecutionResult.Success, "success");

        Assert.Equal(CommandStatus.Verified, await StatusOf(db, "cmd-1"));
        // A verified command is no longer offered for claiming.
        Assert.Null(await queue.ClaimNextDueAsync("worker-1"));
    }

    [Fact]
    public async Task Complete_without_outcome_becomes_failed()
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
        await queue.CompleteAsync("cmd-1", command!.ClaimToken!, CommandExecutionResult.Failure, null);

        Assert.Equal(CommandStatus.Failed, await StatusOf(db, "cmd-1"));
    }

    [Fact]
    public async Task Phased_transition_claimed_to_verified_through_typed_states()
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
        Assert.Equal(CommandStatus.Claimed, command.Status);

        // Intermediate states are never success and are not offered for claiming.
        await queue.DispatchAsync("cmd-1", command.ClaimToken!);
        Assert.Equal(CommandStatus.Dispatched, await StatusOf(db, "cmd-1"));
        Assert.Null(await queue.ClaimNextDueAsync("worker-2"));

        await queue.AcknowledgeAsync("cmd-1", command.ClaimToken!);
        Assert.Equal(CommandStatus.Acknowledged, await StatusOf(db, "cmd-1"));

        // Only verified is terminal success.
        await queue.VerifyAsync("cmd-1", command.ClaimToken!, "external effect confirmed");
        Assert.Equal(CommandStatus.Verified, await StatusOf(db, "cmd-1"));
        Assert.Null(await queue.ClaimNextDueAsync("worker-2"));
    }

    [Fact]
    public async Task Transition_from_wrong_source_state_throws()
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

        // Verify requires acknowledged, not claimed — no skipping steps, no fake success.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.VerifyAsync("cmd-1", command.ClaimToken!, "success"));

        // Status is unchanged by the failed transition.
        Assert.Equal(CommandStatus.Claimed, await StatusOf(db, "cmd-1"));

        // Dispatching again from dispatched is not allowed.
        await queue.DispatchAsync("cmd-1", command.ClaimToken!);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            queue.DispatchAsync("cmd-1", command.ClaimToken!));
    }

    [Fact]
    public async Task Expired_queued_command_is_not_claimable()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5),
        });

        var marked = await queue.MarkExpiredAsync();
        Assert.Equal(1, marked);
        Assert.Equal(CommandStatus.Expired, await StatusOf(db, "cmd-1"));
        Assert.Null(await queue.ClaimNextDueAsync("worker-1"));
    }

    [Fact]
    public async Task Non_idempotent_stale_claim_becomes_uncertain_and_is_not_returned()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "delete",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        await Task.Delay(150);

        var reclaimed = await queue.ReconcileStaleClaimsAsync();
        Assert.Empty(reclaimed); // never auto-retried
        Assert.Equal(CommandStatus.Uncertain, await StatusOf(db, "cmd-1"));

        // Visible for operator review, but not claimable.
        var stale = await queue.ListStaleClaimsAsync();
        Assert.Single(stale);
        Assert.Equal("cmd-1", stale[0].CommandId);
        Assert.Equal(CommandStatus.Uncertain, stale[0].Status);
        Assert.Null(await queue.ClaimNextDueAsync("worker-2"));
    }

    // R2-004: Eliminate string-based command success inference. A failure
    // message must never produce a verified outcome.

    [Fact]
    public async Task Complete_with_failure_message_becomes_failed_not_verified()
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

        // A failure message (with failure indicator) must never produce verified.
        await queue.CompleteAsync("cmd-1", command!.ClaimToken!, CommandExecutionResult.Failure, "connection refused");

        Assert.Equal(CommandStatus.Failed, await StatusOf(db, "cmd-1"));
        Assert.Null(await queue.ClaimNextDueAsync("worker-1"));
    }

    [Fact]
    public async Task Complete_with_error_outcome_becomes_failed_not_verified()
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

        await queue.CompleteAsync("cmd-1", command!.ClaimToken!, CommandExecutionResult.Failure, "operation failed");

        Assert.Equal(CommandStatus.Failed, await StatusOf(db, "cmd-1"));
    }

    [Fact]
    public async Task Complete_with_success_outcome_becomes_verified()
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

        await queue.CompleteAsync("cmd-1", command!.ClaimToken!, CommandExecutionResult.Success, "success");

        Assert.Equal(CommandStatus.Verified, await StatusOf(db, "cmd-1"));
    }

    // R2-005: Recover dispatched and acknowledged commands after interruption
    // or restart. Idempotent commands reset to queued; non-idempotent become
    // uncertain for operator review.

    [Fact]
    public async Task Recover_interrupted_idempotent_command_reset_to_queued()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "read",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = true,
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        Assert.Equal(CommandStatus.Claimed, command.Status);

        // Dispatch it, then simulate interruption (lease expires).
        await queue.DispatchAsync("cmd-1", command.ClaimToken!);
        await Task.Delay(150);

        var recovered = await queue.RecoverInterruptedCommandsAsync();
        Assert.Single(recovered);
        Assert.Equal("cmd-1", recovered[0].CommandId);
        Assert.Equal(CommandStatus.Queued, recovered[0].Status);

        // Recovered command is claimable again.
        var again = await queue.ClaimNextDueAsync("worker-2");
        Assert.NotNull(again);
        Assert.Equal("cmd-1", again.CommandId);
    }

    [Fact]
    public async Task Recover_interrupted_non_idempotent_command_becomes_uncertain()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "delete",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);

        // Dispatch it, then acknowledge it, then simulate interruption (lease expires).
        await queue.DispatchAsync("cmd-1", command.ClaimToken!);
        await queue.AcknowledgeAsync("cmd-1", command.ClaimToken!);
        await Task.Delay(150);

        var recovered = await queue.RecoverInterruptedCommandsAsync();
        Assert.Empty(recovered); // non-idempotent not auto-returned
        Assert.Equal(CommandStatus.Uncertain, await StatusOf(db, "cmd-1"));

        // Not claimable — requires operator review.
        Assert.Null(await queue.ClaimNextDueAsync("worker-2"));

        // Visible via ListStaleClaimsAsync for operator review.
        var stale = await queue.ListStaleClaimsAsync();
        Assert.Single(stale);
        Assert.Equal("cmd-1", stale[0].CommandId);
        Assert.Equal(CommandStatus.Uncertain, stale[0].Status);
    }

    [Fact]
    public async Task Resolve_uncertain_command_reenqueue_or_fail()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "delete",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        await Task.Delay(150);
        await queue.ReconcileStaleClaimsAsync(); // makes it uncertain

        // Operator chooses to re-enqueue.
        Assert.True(await queue.ResolveUncertainAsync("cmd-1", reenqueue: true));
        Assert.Equal(CommandStatus.Queued, await StatusOf(db, "cmd-1"));
        Assert.NotNull(await queue.ClaimNextDueAsync("worker-2"));
    }

    [Fact]
    public async Task Resolve_uncertain_command_permanent_fail()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db, leaseTtl: TimeSpan.FromMilliseconds(100));

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-1",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "delete",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            IsIdempotent = false,
        });

        var command = await queue.ClaimNextDueAsync("worker-1");
        Assert.NotNull(command);
        await Task.Delay(150);
        await queue.ReconcileStaleClaimsAsync(); // makes it uncertain

        // Operator chooses permanent failure.
        Assert.True(await queue.ResolveUncertainAsync("cmd-1", reenqueue: false));
        Assert.Equal(CommandStatus.Failed, await StatusOf(db, "cmd-1"));
        Assert.Null(await queue.ClaimNextDueAsync("worker-2"));
    }
}
