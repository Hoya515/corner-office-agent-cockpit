using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class WorktreeReservationTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public WorktreeReservationTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Reserve_worktree_atomically_conflicting_spelling_fails()
    {
        using var db = _fixture.CreateDatabase();
        var scheduler = new Scheduler(db);

        // Seed a project and a task (FKs are enforced on this connection).
        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('proj-1', 'Project 1');
INSERT OR IGNORE INTO tasks (task_id, project_id, branch, worktree)
VALUES ('task-owner', 'proj-1', 'feature/abc', '/tmp/wt1');";
            await cmd.ExecuteNonQueryAsync();
        }

        // First reservation succeeds.
        var (reserved1, _) = await scheduler.ReserveWorktreeAsync("task-owner", "/tmp/Wt1");
        Assert.True(reserved1);

        // A different task cannot reserve the same workspace, even spelled differently.
        var (reserved2, reason) = await scheduler.ReserveWorktreeAsync("task-other", "/tmp/wt1");
        Assert.False(reserved2);
        Assert.Contains("already reserved", reason);

        // Same task re-reserving its own path is not granted a second reservation.
        var (reserved3, _) = await scheduler.ReserveWorktreeAsync("task-owner", "/tmp/wt1");
        Assert.False(reserved3);

        // Listing shows the active reservation; spelling may differ in case, so
        // compare case-insensitively (the DB index is COLLATE NOCASE).
        var active = await scheduler.ListActiveReservationsAsync();
        Assert.Single(active);
        Assert.Equal(
            Scheduler.CanonicalizeWorktreePath("/tmp/wt1").ToLowerInvariant(),
            Scheduler.CanonicalizeWorktreePath(active[0]).ToLowerInvariant());

        // Releasing frees the workspace for another task.
        Assert.True(await scheduler.ReleaseWorktreeAsync("task-owner"));
        var (reserved4, _) = await scheduler.ReserveWorktreeAsync("task-other", "/tmp/wt1");
        Assert.True(reserved4);
    }

    [Fact]
    public async Task Release_unknown_task_is_no_op()
    {
        using var db = _fixture.CreateDatabase();
        var scheduler = new Scheduler(db);

        Assert.False(await scheduler.ReleaseWorktreeAsync("no-such-task"));
    }

    [Fact]
    public async Task Reservation_without_database_throws()
    {
        var scheduler = new Scheduler();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scheduler.ReserveWorktreeAsync("task-1", "/tmp/wt1"));
    }

    [Fact]
    public async Task Same_task_can_reacquire_worktree_after_release()
    {
        using var db = _fixture.CreateDatabase();
        var scheduler = new Scheduler(db);

        // Seed a project and task.
        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('proj-1', 'Project 1');
INSERT OR IGNORE INTO tasks (task_id, project_id, branch, worktree)
VALUES ('task-owner', 'proj-1', 'feature/abc', '/tmp/wt1');";
            await cmd.ExecuteNonQueryAsync();
        }

        // First reservation succeeds.
        var (reserved1, _) = await scheduler.ReserveWorktreeAsync("task-owner", "/tmp/Wt1");
        Assert.True(reserved1);

        // Release the reservation.
        Assert.True(await scheduler.ReleaseWorktreeAsync("task-owner"));

        // Same task can re-acquire the same worktree after release.
        var (reserved2, _) = await scheduler.ReserveWorktreeAsync("task-owner", "/tmp/wt1");
        Assert.True(reserved2);
    }

    [Fact]
    public async Task Different_task_cannot_acquire_active_worktree()
    {
        using var db = _fixture.CreateDatabase();
        var scheduler = new Scheduler(db);

        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('proj-1', 'Project 1');
INSERT OR IGNORE INTO tasks (task_id, project_id, branch, worktree)
VALUES ('task-a', 'proj-1', 'feature/abc', '/tmp/wt1'),
       ('task-b', 'proj-1', 'feature/def', '/tmp/wt2');";
            await cmd.ExecuteNonQueryAsync();
        }

        // Task A reserves the worktree.
        var (reservedA, _) = await scheduler.ReserveWorktreeAsync("task-a", "/tmp/Wt1");
        Assert.True(reservedA);

        // Task B cannot reserve the same worktree while task A's reservation is active.
        var (reservedB, reason) = await scheduler.ReserveWorktreeAsync("task-b", "/tmp/wt1");
        Assert.False(reservedB);
        Assert.Contains("already reserved", reason);
    }
}
