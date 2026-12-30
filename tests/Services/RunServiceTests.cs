using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class RunServiceTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public RunServiceTests(DatabaseTestFixture fixture) => _fixture = fixture;

    private static async Task SeedParentRecords(OfficeDatabase db)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('proj-1', 'Project 1');
INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES ('emp-1', 'Employee 1', 0);
INSERT OR IGNORE INTO sessions (session_id, employee_id, project_id)
VALUES ('sess-1', 'emp-1', 'proj-1'), ('sess-2', 'emp-1', 'proj-1'), ('sess-3', 'emp-1', 'proj-1');
INSERT OR IGNORE INTO tasks (task_id, project_id, assigned_employee_id, goal)
VALUES ('task-1', 'proj-1', 'emp-1', 'Task 1'), ('task-2', 'proj-1', 'emp-1', 'Task 2');
";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Create_and_get_run_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        var id = await service.CreateRunAsync(new Run
        {
            RunId = "run-1",
            TaskId = "task-1",
            SessionId = "sess-1",
            HeadSha = "a19a474",
            Branch = "feature/deck-import",
            Worktree = "/e/tcg-companion/.git/worktrees/deck-import",
            StatusLight = StatusLight.Green,
        });

        Assert.Equal("run-1", id);

        var run = await service.GetRunAsync("run-1");
        Assert.NotNull(run);
        Assert.Equal("task-1", run.TaskId);
        Assert.Equal("sess-1", run.SessionId);
        Assert.Equal("a19a474", run.HeadSha);
        Assert.Equal("feature/deck-import", run.Branch);
        Assert.Equal("/e/tcg-companion/.git/worktrees/deck-import", run.Worktree);
        Assert.Equal(StatusLight.Green, run.StatusLight);
        Assert.Null(run.EndedAt);
    }

    [Fact]
    public async Task Get_unknown_run_returns_null()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        var result = await service.GetRunAsync("does-not-exist");
        Assert.Null(result);
    }

    [Fact]
    public async Task List_runs_for_task()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        await service.CreateRunAsync(new Run
        {
            RunId = "run-1",
            TaskId = "task-1",
            SessionId = "sess-1",
            HeadSha = "sha-1",
        });
        await service.CreateRunAsync(new Run
        {
            RunId = "run-2",
            TaskId = "task-1",
            SessionId = "sess-2",
            HeadSha = "sha-2",
        });
        await service.CreateRunAsync(new Run
        {
            RunId = "run-3",
            TaskId = "task-2",
            SessionId = "sess-3",
            HeadSha = "sha-3",
        });

        var task1Runs = await service.ListRunsForTaskAsync("task-1");
        Assert.Equal(2, task1Runs.Count);

        var task2Runs = await service.ListRunsForTaskAsync("task-2");
        Assert.Single(task2Runs);
    }

    [Fact]
    public async Task List_active_runs_excludes_ended()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        await service.CreateRunAsync(new Run
        {
            RunId = "run-active",
            TaskId = "task-1",
            SessionId = "sess-1",
        });
        await service.CreateRunAsync(new Run
        {
            RunId = "run-ended",
            TaskId = "task-1",
            SessionId = "sess-2",
        });
        await service.EndRunAsync("run-ended");

        var active = await service.ListActiveRunsAsync();
        Assert.Single(active);
        Assert.Equal("run-active", active[0].RunId);
    }

    [Fact]
    public async Task Update_run_changes_head_sha_and_status()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        await service.CreateRunAsync(new Run
        {
            RunId = "run-1",
            TaskId = "task-1",
            SessionId = "sess-1",
            HeadSha = "old-sha",
            StatusLight = StatusLight.Blue,
        });

        var updated = await service.UpdateRunAsync("run-1", "new-sha", "feature/x", "/wt/x", StatusLight.Red);

        Assert.True(updated);

        var run = await service.GetRunAsync("run-1");
        Assert.NotNull(run);
        Assert.Equal("new-sha", run.HeadSha);
        Assert.Equal("feature/x", run.Branch);
        Assert.Equal("/wt/x", run.Worktree);
        Assert.Equal(StatusLight.Red, run.StatusLight);
    }

    [Fact]
    public async Task Update_unknown_run_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        var updated = await service.UpdateRunAsync("does-not-exist", "sha", null, null, null);
        Assert.False(updated);
    }

    [Fact]
    public async Task End_run_sets_ended_at()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        await service.CreateRunAsync(new Run
        {
            RunId = "run-1",
            TaskId = "task-1",
            SessionId = "sess-1",
        });

        var ended = await service.EndRunAsync("run-1");
        Assert.True(ended);

        var run = await service.GetRunAsync("run-1");
        Assert.NotNull(run);
        Assert.NotNull(run.EndedAt);

        // Ending again returns false
        var endedAgain = await service.EndRunAsync("run-1");
        Assert.False(endedAgain);
    }

    [Fact]
    public async Task End_unknown_run_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new RunService(db);

        var ended = await service.EndRunAsync("does-not-exist");
        Assert.False(ended);
    }
}
