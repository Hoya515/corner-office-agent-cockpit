namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Run lifecycle service. A run is a single execution of a task, isolated in a
/// worktree with its own audit trail. Run IDs are stable and separate from
/// employee/project/task/session IDs. The head SHA supports exact-head QA
/// verification.
/// </summary>
public sealed class RunService
{
    private readonly OfficeDatabase _db;

    public RunService(OfficeDatabase db) => _db = db;

    /// <summary>
    /// Creates a new run. Returns the run ID.
    /// </summary>
    public async Task<string> CreateRunAsync(Run run,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(run.RunId) ? Guid.NewGuid().ToString("N") : run.RunId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO runs
    (run_id, task_id, session_id, head_sha, branch, worktree,
     started_at, ended_at, status_light)
VALUES (@id, @taskId, @sessionId, @headSha, @branch, @worktree,
        @startedAt, @endedAt, @statusLight)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@taskId", run.TaskId);
        cmd.Parameters.AddWithValue("@sessionId", run.SessionId);
        cmd.Parameters.AddWithValue("@headSha", (object?)run.HeadSha ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@branch", (object?)run.Branch ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@worktree", (object?)run.Worktree ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@startedAt", run.StartedAt.ToString("o"));
        cmd.Parameters.AddWithValue("@endedAt", (object?)run.EndedAt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@statusLight", (int)run.StatusLight);

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Gets a run by ID. Returns null if not found.
    /// </summary>
    public async Task<Run?> GetRunAsync(string runId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT run_id, task_id, session_id, head_sha, branch, worktree,
       started_at, ended_at, status_light
FROM runs
WHERE run_id = @id";
        cmd.Parameters.AddWithValue("@id", runId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadRun(reader);
    }

    /// <summary>
    /// Lists all runs for a task.
    /// </summary>
    public async Task<IReadOnlyList<Run>> ListRunsForTaskAsync(string taskId,
        CancellationToken ct = default)
    {
        var results = new List<Run>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT run_id, task_id, session_id, head_sha, branch, worktree,
       started_at, ended_at, status_light
FROM runs
WHERE task_id = @taskId
ORDER BY started_at DESC";
        cmd.Parameters.AddWithValue("@taskId", taskId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadRun(reader));
        }
        return results;
    }

    /// <summary>
    /// Lists all active runs (no ended_at).
    /// </summary>
    public async Task<IReadOnlyList<Run>> ListActiveRunsAsync(CancellationToken ct = default)
    {
        var results = new List<Run>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT run_id, task_id, session_id, head_sha, branch, worktree,
       started_at, ended_at, status_light
FROM runs
WHERE ended_at IS NULL
ORDER BY started_at ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadRun(reader));
        }
        return results;
    }

    /// <summary>
    /// Updates a run's head SHA, branch, worktree, and/or status light.
    /// Returns true if found and updated.
    /// </summary>
    public async Task<bool> UpdateRunAsync(string runId, string? headSha,
        string? branch, string? worktree, StatusLight? statusLight,
        CancellationToken ct = default)
    {
        var run = await GetRunAsync(runId, ct);
        if (run is null)
            return false;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE runs
SET head_sha = @headSha, branch = @branch, worktree = @worktree,
    status_light = @statusLight
WHERE run_id = @id";
        cmd.Parameters.AddWithValue("@id", runId);
        cmd.Parameters.AddWithValue("@headSha", (object?)(headSha ?? run.HeadSha) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@branch", (object?)(branch ?? run.Branch) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@worktree", (object?)(worktree ?? run.Worktree) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@statusLight", (int)(statusLight ?? run.StatusLight));

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    /// <summary>
    /// Ends a run (sets ended_at). Returns true if found and ended.
    /// </summary>
    public async Task<bool> EndRunAsync(string runId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE runs
SET ended_at = @endedAt
WHERE run_id = @id AND ended_at IS NULL";
        cmd.Parameters.AddWithValue("@id", runId);
        cmd.Parameters.AddWithValue("@endedAt", DateTimeOffset.UtcNow.ToString("o"));

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    private static Run ReadRun(SqliteDataReader reader)
    {
        return new Run
        {
            RunId = reader.GetString(0),
            TaskId = reader.GetString(1),
            SessionId = reader.GetString(2),
            HeadSha = reader.IsDBNull(3) ? null : reader.GetString(3),
            Branch = reader.IsDBNull(4) ? null : reader.GetString(4),
            Worktree = reader.IsDBNull(5) ? null : reader.GetString(5),
            StartedAt = DateTimeOffset.Parse(reader.GetString(6)),
            EndedAt = reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7)),
            StatusLight = (StatusLight)reader.GetInt32(8)
        };
    }
}
