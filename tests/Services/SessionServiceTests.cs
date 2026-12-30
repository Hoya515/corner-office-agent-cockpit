using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class SessionServiceTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public SessionServiceTests(DatabaseTestFixture fixture) => _fixture = fixture;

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
    public async Task Create_and_get_session_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        var id = await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-1",
            EmployeeId = "emp-1",
            ProjectId = "proj-1",
            CurrentTask = "Implement deck import",
            StatusLight = StatusLight.Green,
        });

        Assert.Equal("sess-1", id);

        var session = await service.GetSessionAsync("sess-1");
        Assert.NotNull(session);
        Assert.Equal("emp-1", session.EmployeeId);
        Assert.Equal("proj-1", session.ProjectId);
        Assert.Equal("Implement deck import", session.CurrentTask);
        Assert.Equal(StatusLight.Green, session.StatusLight);
        Assert.Null(session.EndedAt);
    }

    [Fact]
    public async Task Get_unknown_session_returns_null()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        var result = await service.GetSessionAsync("does-not-exist");
        Assert.Null(result);
    }

    [Fact]
    public async Task List_sessions_for_employee()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-1",
            EmployeeId = "emp-1",
            ProjectId = "proj-1",
        });
        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-2",
            EmployeeId = "emp-1",
            ProjectId = "proj-2",
        });
        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-3",
            EmployeeId = "emp-2",
            ProjectId = "proj-1",
        });

        var emp1Sessions = await service.ListSessionsForEmployeeAsync("emp-1");
        Assert.Equal(2, emp1Sessions.Count);

        var emp2Sessions = await service.ListSessionsForEmployeeAsync("emp-2");
        Assert.Single(emp2Sessions);
    }

    [Fact]
    public async Task List_sessions_for_project()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-1",
            EmployeeId = "emp-1",
            ProjectId = "proj-1",
        });
        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-2",
            EmployeeId = "emp-2",
            ProjectId = "proj-1",
        });
        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-3",
            EmployeeId = "emp-1",
            ProjectId = "proj-2",
        });

        var proj1Sessions = await service.ListSessionsForProjectAsync("proj-1");
        Assert.Equal(2, proj1Sessions.Count);

        var proj2Sessions = await service.ListSessionsForProjectAsync("proj-2");
        Assert.Single(proj2Sessions);
    }

    [Fact]
    public async Task List_active_sessions_excludes_ended()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-active",
            EmployeeId = "emp-1",
            ProjectId = "proj-1",
        });
        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-ended",
            EmployeeId = "emp-2",
            ProjectId = "proj-1",
        });
        await service.EndSessionAsync("sess-ended");

        var active = await service.ListActiveSessionsAsync();
        Assert.Single(active);
        Assert.Equal("sess-active", active[0].SessionId);
    }

    [Fact]
    public async Task Update_session_changes_task_and_status()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-1",
            EmployeeId = "emp-1",
            ProjectId = "proj-1",
            CurrentTask = "Original task",
            StatusLight = StatusLight.Blue,
        });

        var updated = await service.UpdateSessionAsync("sess-1", "New task", StatusLight.Red);

        Assert.True(updated);

        var session = await service.GetSessionAsync("sess-1");
        Assert.NotNull(session);
        Assert.Equal("New task", session.CurrentTask);
        Assert.Equal(StatusLight.Red, session.StatusLight);
    }

    [Fact]
    public async Task Update_unknown_session_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        var updated = await service.UpdateSessionAsync("does-not-exist", "task", StatusLight.Green);
        Assert.False(updated);
    }

    [Fact]
    public async Task End_session_sets_ended_at()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        await service.CreateSessionAsync(new Session
        {
            SessionId = "sess-1",
            EmployeeId = "emp-1",
            ProjectId = "proj-1",
        });

        var ended = await service.EndSessionAsync("sess-1");
        Assert.True(ended);

        var session = await service.GetSessionAsync("sess-1");
        Assert.NotNull(session);
        Assert.NotNull(session.EndedAt);

        // Ending again returns false (already ended)
        var endedAgain = await service.EndSessionAsync("sess-1");
        Assert.False(endedAgain);
    }

    [Fact]
    public async Task End_unknown_session_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        await SeedParentRecords(db);
        var service = new SessionService(db);

        var ended = await service.EndSessionAsync("does-not-exist");
        Assert.False(ended);
    }
}
