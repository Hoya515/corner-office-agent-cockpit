using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace CornerOffice.Cockpit.Engine.Controllers;

/// <summary>
/// Project lifecycle endpoints. Projects map to departments and scope tasks,
/// agent events, permissions, and credentials.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class ProjectsController : ControllerBase
{
    private readonly ProjectService _projectService;

    public ProjectsController(ProjectService projectService) => _projectService = projectService;

    /// <summary>
    /// Creates a new project.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<string>> CreateProject([FromBody] Project project,
        CancellationToken ct = default)
    {
        var id = await _projectService.CreateProjectAsync(project, ct);
        return CreatedAtAction(nameof(GetProject), new { projectId = id }, id);
    }

    /// <summary>
    /// Gets a project by ID.
    /// </summary>
    [HttpGet("{projectId}")]
    public async Task<ActionResult<Project>> GetProject(string projectId,
        CancellationToken ct = default)
    {
        var project = await _projectService.GetProjectAsync(projectId, ct);
        if (project is null)
            return NotFound();
        return project;
    }

    /// <summary>
    /// Lists all non-archived projects.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Project>>> ListProjects(CancellationToken ct = default)
    {
        var projects = await _projectService.ListProjectsAsync(ct);
        return Ok(projects);
    }

    /// <summary>
    /// Updates an existing project.
    /// </summary>
    [HttpPut("{projectId}")]
    public async Task<ActionResult> UpdateProject(string projectId, [FromBody] Project project,
        CancellationToken ct = default)
    {
        var updated = await _projectService.UpdateProjectAsync(projectId, project, ct);
        if (!updated)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Archives a project (soft delete).
    /// </summary>
    [HttpPost("{projectId}/archive")]
    public async Task<ActionResult> ArchiveProject(string projectId, CancellationToken ct = default)
    {
        var archived = await _projectService.ArchiveProjectAsync(projectId, ct);
        if (!archived)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Restores an archived project.
    /// </summary>
    [HttpPost("{projectId}/restore")]
    public async Task<ActionResult> RestoreProject(string projectId, CancellationToken ct = default)
    {
        var restored = await _projectService.RestoreProjectAsync(projectId, ct);
        if (!restored)
            return NotFound();
        return NoContent();
    }
}
