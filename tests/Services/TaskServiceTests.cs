using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class TaskServiceTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public TaskServiceTests(DatabaseTestFixture fixture) => _fixture = fixture;

    private static async Task SeedParentRecords(OfficeDatabase db)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('proj-1', 'Project 1'), ('proj-2', 'Project 2');
INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES ('emp-1', 'Employee 1', 0), ('emp-2', 'Employee 2', 1);
";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Create_and_get_task_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        var id = await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            AssignedEmployeeId = "emp-1",
            Dependencies = "[\"task-0\"]",
            Goal = "Implement deck import",
            Scope = "services/import",
            AcceptanceCriteria = "All parser tests pass",
            Risk = "Low - isolated service",
            RequiredOwnerDecisions = "None",
            Branch = "feature/deck-import",
            Worktree = "/e/tcg-companion/.git/worktrees/deck-import",
        });

        Assert.Equal("task-1", id);

        var task = await service.GetTaskAsync("task-1");
        Assert.NotNull(task);
        Assert.Equal("proj-1", task.ProjectId);
        Assert.Equal("emp-1", task.AssignedEmployeeId);
        Assert.Equal("[\"task-0\"]", task.Dependencies);
        Assert.Equal("Implement deck import", task.Goal);
        Assert.Equal("services/import", task.Scope);
        Assert.Equal("All parser tests pass", task.AcceptanceCriteria);
        Assert.Equal("Low - isolated service", task.Risk);
        Assert.Equal("None", task.RequiredOwnerDecisions);
        Assert.Equal("feature/deck-import", task.Branch);
        Assert.Equal("/e/tcg-companion/.git/worktrees/deck-import", task.Worktree);
    }

    [Fact]
    public async Task Get_unknown_task_returns_null()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        var result = await service.GetTaskAsync("does-not-exist");
        Assert.Null(result);
    }

    [Fact]
    public async Task List_tasks_for_project()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Goal = "Task 1",
        });
        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-2",
            ProjectId = "proj-1",
            Goal = "Task 2",
        });
        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-3",
            ProjectId = "proj-2",
            Goal = "Task 3",
        });

        var proj1Tasks = await service.ListTasksForProjectAsync("proj-1");
        Assert.Equal(2, proj1Tasks.Count);

        var proj2Tasks = await service.ListTasksForProjectAsync("proj-2");
        Assert.Single(proj2Tasks);
    }

    [Fact]
    public async Task List_tasks_for_employee()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            AssignedEmployeeId = "emp-1",
            Goal = "Task 1",
        });
        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-2",
            ProjectId = "proj-1",
            AssignedEmployeeId = "emp-1",
            Goal = "Task 2",
        });
        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-3",
            ProjectId = "proj-1",
            AssignedEmployeeId = "emp-2",
            Goal = "Task 3",
        });

        var emp1Tasks = await service.ListTasksForEmployeeAsync("emp-1");
        Assert.Equal(2, emp1Tasks.Count);

        var emp2Tasks = await service.ListTasksForEmployeeAsync("emp-2");
        Assert.Single(emp2Tasks);
    }

    [Fact]
    public async Task Assign_and_unassign_task()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        await service.CreateTaskAsync(new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Goal = "Task",
        });

        var assigned = await service.AssignTaskAsync("task-1", "emp-1");
        Assert.True(assigned);

        var task = await service.GetTaskAsync("task-1");
        Assert.NotNull(task);
        Assert.Equal("emp-1", task.AssignedEmployeeId);

        var unassigned = await service.UnassignTaskAsync("task-1");
        Assert.True(unassigned);

        task = await service.GetTaskAsync("task-1");
        Assert.NotNull(task);
        Assert.Null(task.AssignedEmployeeId);
    }

    [Fact]
    public async Task Assign_unknown_task_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        var assigned = await service.AssignTaskAsync("does-not-exist", "emp-1");
        Assert.False(assigned);
    }

    [Fact]
    public async Task Unassign_unknown_task_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new TaskService(db);

        var unassigned = await service.UnassignTaskAsync("does-not-exist");
        Assert.False(unassigned);
    }
}
