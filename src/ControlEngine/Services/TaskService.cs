namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Task lifecycle service. A task is a unit of work within a project, scoped to
/// tasks/agent events/permissions/credentials. Tasks may have dependencies and can
/// be assigned to employees. Dependencies are stored as a JSON array of task IDs.
/// </summary>
public sealed class TaskService
{
    private readonly OfficeDatabase _db;

    public TaskService(OfficeDatabase db) => _db = db;

    /// <summary>
    /// Creates a new task. Returns the task ID.
    /// </summary>
    public async Task<string> CreateTaskAsync(CockpitTask task,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(task.TaskId) ? Guid.NewGuid().ToString("N") : task.TaskId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO tasks
    (task_id, project_id, assigned_employee_id, dependencies, goal, scope,
     acceptance_criteria, risk, required_owner_decisions, branch, worktree, created_at)
VALUES (@id, @projectId, @assignedEmployeeId, @dependencies, @goal, @scope,
        @acceptanceCriteria, @risk, @requiredOwnerDecisions, @branch, @worktree, @createdAt)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@projectId", task.ProjectId);
        cmd.Parameters.AddWithValue("@assignedEmployeeId", (object?)task.AssignedEmployeeId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@dependencies", (object?)task.Dependencies ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@goal", (object?)task.Goal ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@scope", (object?)task.Scope ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@acceptanceCriteria", (object?)task.AcceptanceCriteria ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@risk", (object?)task.Risk ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@requiredOwnerDecisions", (object?)task.RequiredOwnerDecisions ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@branch", (object?)task.Branch ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@worktree", (object?)task.Worktree ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAt", task.CreatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Gets a task by ID. Returns null if not found.
    /// </summary>
    public async Task<CockpitTask?> GetTaskAsync(string taskId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT task_id, project_id, assigned_employee_id, dependencies, goal, scope,
       acceptance_criteria, risk, required_owner_decisions, branch, worktree, created_at
FROM tasks
WHERE task_id = @id";
        cmd.Parameters.AddWithValue("@id", taskId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadTask(reader);
    }

    /// <summary>
    /// Lists all tasks for a project.
    /// </summary>
    public async Task<IReadOnlyList<CockpitTask>> ListTasksForProjectAsync(string projectId,
        CancellationToken ct = default)
    {
        var results = new List<CockpitTask>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT task_id, project_id, assigned_employee_id, dependencies, goal, scope,
       acceptance_criteria, risk, required_owner_decisions, branch, worktree, created_at
FROM tasks
WHERE project_id = @projectId
ORDER BY created_at ASC";
        cmd.Parameters.AddWithValue("@projectId", projectId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadTask(reader));
        }
        return results;
    }

    /// <summary>
    /// Lists all tasks assigned to an employee.
    /// </summary>
    public async Task<IReadOnlyList<CockpitTask>> ListTasksForEmployeeAsync(string employeeId,
        CancellationToken ct = default)
    {
        var results = new List<CockpitTask>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT task_id, project_id, assigned_employee_id, dependencies, goal, scope,
       acceptance_criteria, risk, required_owner_decisions, branch, worktree, created_at
FROM tasks
WHERE assigned_employee_id = @employeeId
ORDER BY created_at ASC";
        cmd.Parameters.AddWithValue("@employeeId", employeeId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadTask(reader));
        }
        return results;
    }

    /// <summary>
    /// Assigns a task to an employee. Returns true if found and assigned.
    /// </summary>
    public async Task<bool> AssignTaskAsync(string taskId, string employeeId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE tasks
SET assigned_employee_id = @employeeId
WHERE task_id = @id";
        cmd.Parameters.AddWithValue("@id", taskId);
        cmd.Parameters.AddWithValue("@employeeId", employeeId);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    /// <summary>
    /// Unassigns a task from its employee. Returns true if found and unassigned.
    /// </summary>
    public async Task<bool> UnassignTaskAsync(string taskId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE tasks
SET assigned_employee_id = NULL
WHERE task_id = @id";
        cmd.Parameters.AddWithValue("@id", taskId);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    private static CockpitTask ReadTask(SqliteDataReader reader)
    {
        return new CockpitTask
        {
            TaskId = reader.GetString(0),
            ProjectId = reader.GetString(1),
            AssignedEmployeeId = reader.IsDBNull(2) ? null : reader.GetString(2),
            Dependencies = reader.IsDBNull(3) ? null : reader.GetString(3),
            Goal = reader.IsDBNull(4) ? null : reader.GetString(4),
            Scope = reader.IsDBNull(5) ? null : reader.GetString(5),
            AcceptanceCriteria = reader.IsDBNull(6) ? null : reader.GetString(6),
            Risk = reader.IsDBNull(7) ? null : reader.GetString(7),
            RequiredOwnerDecisions = reader.IsDBNull(8) ? null : reader.GetString(8),
            Branch = reader.IsDBNull(9) ? null : reader.GetString(9),
            Worktree = reader.IsDBNull(10) ? null : reader.GetString(10),
            CreatedAt = DateTimeOffset.Parse(reader.GetString(11))
        };
    }
}
