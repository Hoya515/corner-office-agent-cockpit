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
    public async Task Enqueue_and_dequeue_round_trips()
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

        var command = await queue.DequeueDueAsync();
        Assert.NotNull(command);
        Assert.Equal("cmd-1", command.CommandId);
        Assert.Equal("task", command.TargetType);
        Assert.Equal("start", command.Operation);
        Assert.True(command.IsIdempotent);
    }

    [Fact]
    public async Task Dequeue_returns_null_when_no_pending_commands()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        var command = await queue.DequeueDueAsync();
        Assert.Null(command);
    }

    [Fact]
    public async Task Expired_commands_are_not_dequeued()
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

        var command = await queue.DequeueDueAsync();
        Assert.Null(command);
    }

    [Fact]
    public async Task Complete_removes_command()
    {
        using var db = _fixture.CreateDatabase();
        var queue = new CommandQueue(db);

        await queue.EnqueueAsync(new Command
        {
            CommandId = "cmd-2",
            TargetType = "task",
            TargetId = "task-1",
            Operation = "start",
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });

        await queue.CompleteAsync("cmd-2", "success");

        var remaining = await queue.DequeueDueAsync();
        Assert.Null(remaining);
    }

    [Fact]
    public async Task List_pending_returns_all_non_expired()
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
