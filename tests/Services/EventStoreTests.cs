using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;
using Xunit;
using System.Linq;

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
    public async Task Append_assigns_server_cursor_and_read_since_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        // Caller-supplied cursor (0) is ignored; server assigns starting at 1.
        await store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Payload = "{\"tool\":\"read\"}",
            OccurredAt = DateTimeOffset.UtcNow,
            Cursor = 0,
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
            Cursor = 0,
        });

        var events = await store.ReadSinceAsync("session-1", 0);
        Assert.Equal(2, events.Count);
        Assert.Equal("evt-1", events[0].EventId);
        Assert.Equal("evt-2", events[1].EventId);
        Assert.Equal(1, events[0].Cursor);
        Assert.Equal(2, events[1].Cursor);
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
            Cursor = 0,
        });
        await store.AppendAsync(new Event
        {
            EventId = "evt-2",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Cursor = 0,
        });

        // Read after cursor 1: evt-1 (cursor 1) is excluded, evt-2 (cursor 2) included.
        var events = await store.ReadSinceAsync("session-1", 1);
        Assert.Single(events);
        Assert.Equal("evt-2", events[0].EventId);
        Assert.Equal(2, events[0].Cursor);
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
            Cursor = 0,
        });
        await store.AppendAsync(new Event
        {
            EventId = "evt-2",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Cursor = 0,
        });

        var cursor = await store.GetCursorAsync("session-1");
        Assert.Equal(2, cursor);
    }

    [Fact]
    public async Task Get_cursor_returns_zero_for_empty_session()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);

        var cursor = await store.GetCursorAsync("empty-session");
        Assert.Equal(0, cursor);
    }

    [Fact]
    public async Task Duplicate_event_id_is_deduplicated()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        await store.AppendAsync(new Event
        {
            EventId = "evt-dup",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Cursor = 0,
        });
        await store.AppendAsync(new Event
        {
            EventId = "evt-dup",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Cursor = 0,
        });

        var events = await store.ReadSinceAsync("session-1", 0);
        Assert.Single(events);
        Assert.Equal("evt-dup", events[0].EventId);
    }

    [Fact]
    public async Task Append_rejects_unknown_session_id()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "no-session",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Cursor = 0,
        }));

        Assert.Contains("no-session", ex.Message);
        Assert.Empty(await store.ReadSinceAsync("no-session", 0));
    }

    [Fact]
    public async Task Append_rejects_mismatched_employee_id()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        // Add a second employee in the same project to make the mismatch concrete.
        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = "INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES ('employee-2', 'Employee 2', 0)";
            await cmd.ExecuteNonQueryAsync();
        }

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "session-1",
            EmployeeId = "employee-2",
            ProjectId = "project-1",
            Type = "tool_call",
            Cursor = 0,
        }));

        Assert.Contains("employee-2", ex.Message);
        Assert.Contains("employee-1", ex.Message);
    }

    [Fact]
    public async Task Append_rejects_mismatched_project_id()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('project-2', 'Project 2');
INSERT OR IGNORE INTO sessions (session_id, employee_id, project_id)
VALUES ('session-2', 'employee-1', 'project-2');";
            await cmd.ExecuteNonQueryAsync();
        }

        // event-1's session (session-1) belongs to project-1, but event claims project-2.
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => store.AppendAsync(new Event
        {
            EventId = "evt-1",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-2",
            Type = "tool_call",
            Cursor = 0,
        }));

        Assert.Contains("project-2", ex.Message);
        Assert.Contains("project-1", ex.Message);
    }

    [Fact]
    public async Task Append_accepts_valid_attribution_and_writes_event()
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
            Cursor = 0,
        });

        var events = await store.ReadSinceAsync("session-1", 0);
        Assert.Single(events);
        Assert.Equal("evt-1", events[0].EventId);
    }

    [Fact]
    public async Task Concurrent_appends_are_assigned_unique_monotonic_cursors()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        // Fire many concurrent appends for the same session. Each must receive a
        // distinct, monotonically increasing cursor — no two appends may share a
        // cursor, which would break per-session ordering.
        var tasks = Enumerable.Range(0, 25).Select(i => store.AppendAsync(new Event
        {
            EventId = $"evt-concurrent-{i}",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Payload = $"{{\"i\":{i}}}",
            Cursor = 0,
        }));
        await Task.WhenAll(tasks);

        var events = await store.ReadSinceAsync("session-1", 0);
        Assert.Equal(25, events.Count);
        var cursors = events.Select(e => e.Cursor).OrderBy(c => c).ToList();
        Assert.Equal(Enumerable.Range(1, 25).Select(i => (long)i), cursors);
    }

    [Fact]
    public async Task Late_event_gets_higher_cursor_and_is_not_missed()
    {
        using var db = _fixture.CreateDatabase();
        var store = new EventStore(db);
        await SeedParentRecords(db);

        await store.AppendAsync(new Event
        {
            EventId = "evt-early",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "tool_call",
            Cursor = 0,
        });

        var cursorAfterFirst = await store.GetCursorAsync("session-1");

        // A late event appended later gets a higher cursor.
        await store.AppendAsync(new Event
        {
            EventId = "evt-late",
            SessionId = "session-1",
            EmployeeId = "employee-1",
            ProjectId = "project-1",
            Type = "file_edit",
            Cursor = 0,
        });

        var cursorAfterSecond = await store.GetCursorAsync("session-1");
        Assert.True(cursorAfterSecond > cursorAfterFirst);

        // Reading after the first cursor still returns the late event.
        var events = await store.ReadSinceAsync("session-1", cursorAfterFirst);
        Assert.Single(events);
        Assert.Equal("evt-late", events[0].EventId);
    }
}
