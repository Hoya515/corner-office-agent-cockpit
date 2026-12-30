namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Session lifecycle service. Sessions link an employee to a project for a run of
/// work. Session IDs are stable and separate from employee/project/task/run IDs.
/// Status lights track the employee's current state (green=busy, yellow=waiting on
/// you, red=stuck/error, blue=idle/on break, gray=offline or unknown).
/// </summary>
public sealed class SessionService
{
    private readonly OfficeDatabase _db;

    public SessionService(OfficeDatabase db) => _db = db;

    /// <summary>
    /// Creates a new session linking an employee to a project. Returns the session ID.
    /// </summary>
    public async Task<string> CreateSessionAsync(Session session,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(session.SessionId) ? Guid.NewGuid().ToString("N") : session.SessionId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO sessions
    (session_id, employee_id, project_id, started_at, ended_at,
     current_task, status_light)
VALUES (@id, @employeeId, @projectId, @startedAt, @endedAt,
        @currentTask, @statusLight)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@employeeId", session.EmployeeId);
        cmd.Parameters.AddWithValue("@projectId", session.ProjectId);
        cmd.Parameters.AddWithValue("@startedAt", session.StartedAt.ToString("o"));
        cmd.Parameters.AddWithValue("@endedAt", (object?)session.EndedAt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@currentTask", (object?)session.CurrentTask ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@statusLight", (int)session.StatusLight);

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Gets a session by ID. Returns null if not found.
    /// </summary>
    public async Task<Session?> GetSessionAsync(string sessionId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT session_id, employee_id, project_id, started_at, ended_at,
       current_task, status_light
FROM sessions
WHERE session_id = @id";
        cmd.Parameters.AddWithValue("@id", sessionId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadSession(reader);
    }

    /// <summary>
    /// Lists all sessions for an employee.
    /// </summary>
    public async Task<IReadOnlyList<Session>> ListSessionsForEmployeeAsync(string employeeId,
        CancellationToken ct = default)
    {
        var results = new List<Session>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT session_id, employee_id, project_id, started_at, ended_at,
       current_task, status_light
FROM sessions
WHERE employee_id = @employeeId
ORDER BY started_at DESC";
        cmd.Parameters.AddWithValue("@employeeId", employeeId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadSession(reader));
        }
        return results;
    }

    /// <summary>
    /// Lists all sessions for a project.
    /// </summary>
    public async Task<IReadOnlyList<Session>> ListSessionsForProjectAsync(string projectId,
        CancellationToken ct = default)
    {
        var results = new List<Session>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT session_id, employee_id, project_id, started_at, ended_at,
       current_task, status_light
FROM sessions
WHERE project_id = @projectId
ORDER BY started_at DESC";
        cmd.Parameters.AddWithValue("@projectId", projectId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadSession(reader));
        }
        return results;
    }

    /// <summary>
    /// Lists all active sessions (no ended_at).
    /// </summary>
    public async Task<IReadOnlyList<Session>> ListActiveSessionsAsync(CancellationToken ct = default)
    {
        var results = new List<Session>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT session_id, employee_id, project_id, started_at, ended_at,
       current_task, status_light
FROM sessions
WHERE ended_at IS NULL
ORDER BY started_at ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadSession(reader));
        }
        return results;
    }

    /// <summary>
    /// Updates a session's current task and/or status light. Returns true if found and updated.
    /// </summary>
    public async Task<bool> UpdateSessionAsync(string sessionId, string? currentTask,
        StatusLight? statusLight, CancellationToken ct = default)
    {
        var session = await GetSessionAsync(sessionId, ct);
        if (session is null)
            return false;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE sessions
SET current_task = @currentTask, status_light = @statusLight
WHERE session_id = @id";
        cmd.Parameters.AddWithValue("@id", sessionId);
        cmd.Parameters.AddWithValue("@currentTask", (object?)(currentTask ?? session.CurrentTask) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@statusLight", (int)(statusLight ?? session.StatusLight));

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    /// <summary>
    /// Ends a session (sets ended_at). Returns true if found and ended.
    /// </summary>
    public async Task<bool> EndSessionAsync(string sessionId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE sessions
SET ended_at = @endedAt
WHERE session_id = @id AND ended_at IS NULL";
        cmd.Parameters.AddWithValue("@id", sessionId);
        cmd.Parameters.AddWithValue("@endedAt", DateTimeOffset.UtcNow.ToString("o"));

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    private static Session ReadSession(SqliteDataReader reader)
    {
        return new Session
        {
            SessionId = reader.GetString(0),
            EmployeeId = reader.GetString(1),
            ProjectId = reader.GetString(2),
            StartedAt = DateTimeOffset.Parse(reader.GetString(3)),
            EndedAt = reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4)),
            CurrentTask = reader.IsDBNull(5) ? null : reader.GetString(5),
            StatusLight = (StatusLight)reader.GetInt32(6)
        };
    }
}
