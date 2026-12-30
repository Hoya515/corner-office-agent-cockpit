using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class EventStoreTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public EventStoreTests(DatabaseTestFixture fixture) => _fixture = fixture;

    private static async Task SeedParentRecords(OfficeDatabase db)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('project-1', 'Project 1');
INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES ('employee-1', 'Employee 1', 0);
INSERT OR IGNORE INTO sessions (session_id, employee_id, project_id)
VALUES ('session-1', 'employee-1', 'project-1');
";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Append_and_read_since_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        await store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Payload = "{\"tool\":\"read\"}",
            OccurredAt = DateTimeOffset.UtcNow,
            Cursor = 1,
        });
        await store.AppendAsync(new Event
        {
            EventId = "evt-2",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Payload = "{\"file\":\"x.cs\"}",
            OccurredAt = DateTimeOffset.UtcNow,
            Cursor = 2,
        });

        var events = await store.ReadSinceAsync("session-1", 0);
        Assert.Equal(2, events.Count);
        Assert.Equal("evt-1", events[0].EventId);
        Assert.Equal("evt-2", events[1].EventId);
    }

    [Fact]
    public async Task Read_since_excludes_events_at_or_before_cursor()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        await store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Cursor = 1,
        });
        await store.AppendAsync(new Event
        {
            EventId = "evt-2",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Cursor = 2,
        });

        var events = await store.ReadSinceAsync("session-1", 1);
        Assert.Single(events);
        Assert.Equal("evt-2", events[0].EventId);
    }

    [Fact]
    public async Task Read_since_returns_empty_for_unknown_session()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);

        var events = await store.ReadSinceAsync("no-session", 0);
        Assert.Empty(events);
    }

    [Fact]
    public async Task Get_cursor_returns_max_cursor()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        await store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Cursor = 5,
        });
        await store.AppendAsync(new Event
        {
            EventId = "evt-2",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Cursor = 12,
        });

        var cursor = await store.GetCursorAsync("session-1");
        Assert.Equal(12, cursor);
    }

    [Fact]
    public async Task Get_cursor_returns_zero_for_empty_session()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);

        var cursor = await store.GetCursorAsync("empty-session");
        Assert.Equal(0, cursor);
    }
}
