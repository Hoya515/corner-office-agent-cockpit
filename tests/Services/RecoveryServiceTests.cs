using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class RecoveryServiceTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public RecoveryServiceTests(DatabaseTestFixture fixture) => _fixture = fixture;

    private static int _eventCounter;

    private static async Task SeedSessionAndEvent(OfficeDatabase db, string sessionId,
        string employeeId, string projectId, string type, long cursor)
    {
        var eventId = $"evt-{Interlocked.Increment(ref _eventCounter)}";
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES (@pid, 'Project');
INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES (@eid, 'Employee', 0);
INSERT OR IGNORE INTO sessions (session_id, employee_id, project_id)
VALUES (@sid, @eid, @pid);
INSERT OR IGNORE INTO events (event_id, session_id, employee_id, project_id, type, occurred_at, cursor)
VALUES (@evid, @sid, @eid, @pid, @type, @occurredAt, @cursor)";
        cmd.Parameters.AddWithValue("@pid", projectId);
        cmd.Parameters.AddWithValue("@eid", employeeId);
        cmd.Parameters.AddWithValue("@sid", sessionId);
        cmd.Parameters.AddWithValue("@evid", eventId);
        cmd.Parameters.AddWithValue("@type", type);
        cmd.Parameters.AddWithValue("@occurredAt", DateTimeOffset.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("@cursor", cursor);
        await cmd.ExecuteNonQueryAsync();
    }

    private RecoveryService CreateService(OfficeDatabase db)
    {
        var eventStore = new EventStore(db);
        var approvalStore = new ApprovalStore(db);
        var commandQueue = new CommandQueue(db);
        return new RecoveryService(db, eventStore, approvalStore, commandQueue);
    }

    [Fact]
    public async Task Get_session_cursor_returns_zero_for_empty_session()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var cursor = await service.GetSessionCursorAsync("empty-session");
        Assert.Equal(0, cursor);
    }

    [Fact]
    public async Task Get_session_cursor_returns_max_cursor()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "tool_call", 1);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "file_edit", 5);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "decision", 3);

        var cursor = await service.GetSessionCursorAsync("sess-1");
        Assert.Equal(5, cursor);
    }

    [Fact]
    public async Task Replay_events_since_cursor_returns_events_after_cursor()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "tool_call", 1);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "file_edit", 2);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "decision", 3);

        var events = await service.ReplayEventsSinceAsync("sess-1", 1);
        Assert.Equal(2, events.Count);
        Assert.Equal("file_edit", events[0].Type);
        Assert.Equal("decision", events[1].Type);
    }

    [Fact]
    public async Task Replay_events_returns_empty_for_unknown_session()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var events = await service.ReplayEventsSinceAsync("unknown", 0);
        Assert.Empty(events);
    }

    [Fact]
    public async Task Detect_cursor_gaps_returns_gaps()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        // Cursors 1, 2, 5, 6 - gap between 2 and 5
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "a", 1);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "b", 2);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "c", 5);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "d", 6);

        var gaps = await service.DetectCursorGapsAsync("sess-1");
        Assert.Single(gaps);
        Assert.Equal(2, gaps[0].Cursor);
        Assert.Equal(5, gaps[0].NextCursor);
    }

    [Fact]
    public async Task Detect_cursor_gaps_returns_empty_for_consecutive_cursors()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "a", 1);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "b", 2);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "c", 3);

        var gaps = await service.DetectCursorGapsAsync("sess-1");
        Assert.Empty(gaps);
    }

    [Fact]
    public async Task Is_session_stale_returns_false_for_recent_session()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "tool_call", 1);

        var stale = await service.IsSessionStaleAsync("sess-1", TimeSpan.FromMinutes(30));
        Assert.False(stale);
    }

    [Fact]
    public async Task Is_session_stale_returns_true_for_old_session()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        // Insert an event with an old timestamp directly
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('proj-1', 'Project');
INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES ('emp-1', 'Employee', 0);
INSERT OR IGNORE INTO sessions (session_id, employee_id, project_id)
VALUES ('sess-1', 'emp-1', 'proj-1');
INSERT INTO events (event_id, session_id, employee_id, project_id, type, occurred_at, cursor)
VALUES ('evt-old', 'sess-1', 'emp-1', 'proj-1', 'tool_call', @occurredAt, 1)";
        cmd.Parameters.AddWithValue("@occurredAt",
            DateTimeOffset.UtcNow.AddHours(-2).ToString("o"));
        await cmd.ExecuteNonQueryAsync();

        var stale = await service.IsSessionStaleAsync("sess-1", TimeSpan.FromMinutes(30));
        Assert.True(stale);
    }

    [Fact]
    public async Task Is_session_stale_returns_false_for_session_with_no_events()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var stale = await service.IsSessionStaleAsync("no-events", TimeSpan.FromMinutes(30));
        Assert.False(stale);
    }

    [Fact]
    public async Task Check_approval_staleness_unknown_id_returns_true()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var stale = await service.CheckApprovalStalenessAsync("does-not-exist");
        Assert.True(stale);
    }

    [Fact]
    public async Task Check_approval_staleness_current_approval_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        var approvalStore = new ApprovalStore(db);

        await approvalStore.CreateApprovalAsync(new CornerOffice.Cockpit.Shared.Models.ApprovalRequest
        {
            ApprovalId = "approval-1",
            TargetType = "task",
            TargetId = "task-1",
            TargetRevisionFingerprint = "sha-current",
            RequestedBy = "employee-1",
        });

        var stale = await service.CheckApprovalStalenessAsync("approval-1");
        Assert.False(stale);
    }

    [Fact]
    public async Task List_commands_needing_reconciliation_returns_empty_for_none()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var commands = await service.ListCommandsNeedingReconciliationAsync();
        Assert.Empty(commands);
    }

    [Fact]
    public async Task Retry_idempotent_expired_claims_returns_empty_for_none()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var commands = await service.RetryIdempotentExpiredClaimsAsync();
        Assert.Empty(commands);
    }

    [Fact]
    public async Task Get_recovery_summary_returns_session_info()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);
        await SeedSessionAndEvent(db, "sess-1", "emp-1", "proj-1", "tool_call", 1);

        var summary = await service.GetRecoverySummaryAsync("sess-1", TimeSpan.FromMinutes(30));

        Assert.Equal("sess-1", summary.SessionId);
        Assert.Equal(1, summary.Cursor);
        Assert.Equal(0, summary.GapCount);
        Assert.False(summary.IsStale);
        Assert.Equal(TimeSpan.FromMinutes(30), summary.StaleThreshold);
    }

    [Fact]
    public async Task Reconcile_after_restart_returns_empty_for_no_commands()
    {
        using var db = _fixture.CreateDatabase();
        var service = CreateService(db);

        var result = await service.ReconcileAfterRestartAsync();

        Assert.Empty(result.SafeToRetry);
        Assert.Empty(result.NeedsOperatorReview);
    }
}
