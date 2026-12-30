namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Project lifecycle service. Projects map to departments and may link a canonical
/// GitHub repository, working root, roadmap, policies, budget, documentation, and
/// assigned employees. Project selection scopes tasks, agent events, permissions,
/// and credentials.
/// </summary>
public sealed class ProjectService
{
    private readonly OfficeDatabase _db;

    public ProjectService(OfficeDatabase db) => _db = db;

    /// <summary>
    /// Creates a new project. Returns the project ID.
    /// </summary>
    public async Task<string> CreateProjectAsync(Project project,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(project.ProjectId) ? Guid.NewGuid().ToString("N") : project.ProjectId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO projects
    (project_id, name, description, canonical_repository, working_root,
     roadmap, policies, budget, is_archived, created_at)
VALUES (@id, @name, @description, @canonicalRepository, @workingRoot,
        @roadmap, @policies, @budget, @isArchived, @createdAt)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@name", project.Name);
        cmd.Parameters.AddWithValue("@description", (object?)project.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@canonicalRepository", (object?)project.CanonicalRepository ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@workingRoot", (object?)project.WorkingRoot ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@roadmap", (object?)project.Roadmap ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@policies", (object?)project.Policies ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@budget", (object?)project.Budget ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isArchived", project.IsArchived ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAt", project.CreatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Gets a project by ID. Returns null if not found.
    /// </summary>
    public async Task<Project?> GetProjectAsync(string projectId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT project_id, name, description, canonical_repository, working_root,
       roadmap, policies, budget, is_archived, created_at
FROM projects
WHERE project_id = @id";
        cmd.Parameters.AddWithValue("@id", projectId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadProject(reader);
    }

    /// <summary>
    /// Lists all non-archived projects.
    /// </summary>
    public async Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken ct = default)
    {
        var results = new List<Project>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT project_id, name, description, canonical_repository, working_root,
       roadmap, policies, budget, is_archived, created_at
FROM projects
WHERE is_archived = 0
ORDER BY created_at ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadProject(reader));
        }
        return results;
    }

    /// <summary>
    /// Lists all projects including archived ones.
    /// </summary>
    public async Task<IReadOnlyList<Project>> ListAllProjectsAsync(CancellationToken ct = default)
    {
        var results = new List<Project>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT project_id, name, description, canonical_repository, working_root,
       roadmap, policies, budget, is_archived, created_at
FROM projects
ORDER BY created_at ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadProject(reader));
        }
        return results;
    }

    /// <summary>
    /// Updates an existing project. Returns true if the project was found and updated.
    /// </summary>
    public async Task<bool> UpdateProjectAsync(string projectId, Project project,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE projects
SET name = @name, description = @description, canonical_repository = @canonicalRepository,
    working_root = @workingRoot, roadmap = @roadmap, policies = @policies, budget = @budget,
    is_archived = @isArchived
WHERE project_id = @id";
        cmd.Parameters.AddWithValue("@id", projectId);
        cmd.Parameters.AddWithValue("@name", project.Name);
        cmd.Parameters.AddWithValue("@description", (object?)project.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@canonicalRepository", (object?)project.CanonicalRepository ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@workingRoot", (object?)project.WorkingRoot ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@roadmap", (object?)project.Roadmap ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@policies", (object?)project.Policies ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@budget", (object?)project.Budget ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isArchived", project.IsArchived ? 1 : 0);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    /// <summary>
    /// Archives a project (soft delete via is_archived flag). Returns true if found and archived.
    /// </summary>
    public async Task<bool> ArchiveProjectAsync(string projectId,
        CancellationToken ct = default)
    {
        var project = await GetProjectAsync(projectId, ct);
        if (project is null)
            return false;

        project.IsArchived = true;
        return await UpdateProjectAsync(projectId, project, ct);
    }

    /// <summary>
    /// Restores an archived project. Returns true if found and restored.
    /// </summary>
    public async Task<bool> RestoreProjectAsync(string projectId,
        CancellationToken ct = default)
    {
        var project = await GetProjectAsync(projectId, ct);
        if (project is null)
            return false;

        project.IsArchived = false;
        return await UpdateProjectAsync(projectId, project, ct);
    }

    private static Project ReadProject(SqliteDataReader reader)
    {
        return new Project
        {
            ProjectId = reader.GetString(0),
            Name = reader.GetString(1),
            Description = reader.IsDBNull(2) ? null : reader.GetString(2),
            CanonicalRepository = reader.IsDBNull(3) ? null : reader.GetString(3),
            WorkingRoot = reader.IsDBNull(4) ? null : reader.GetString(4),
            Roadmap = reader.IsDBNull(5) ? null : reader.GetString(5),
            Policies = reader.IsDBNull(6) ? null : reader.GetString(6),
            Budget = reader.IsDBNull(7) ? null : reader.GetDecimal(7),
            IsArchived = reader.GetInt32(8) == 1,
            CreatedAt = DateTimeOffset.Parse(reader.GetString(9))
        };
    }
}
