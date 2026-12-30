using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace CornerOffice.Cockpit.Engine.Controllers;

/// <summary>
/// Task lifecycle endpoints. A task is a unit of work within a project with
/// optional dependencies and an assigned employee.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class TasksController : ControllerBase
{
    private readonly TaskService _taskService;

    public TasksController(TaskService taskService) => _taskService = taskService;

    /// <summary>
    /// Creates a new task.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<string>> CreateTask([FromBody] CockpitTask task,
        CancellationToken ct = default)
    {
        var id = await _taskService.CreateTaskAsync(task, ct);
        return CreatedAtAction(nameof(GetTask), new { taskId = id }, id);
    }

    /// <summary>
    /// Gets a task by ID.
    /// </summary>
    [HttpGet("{taskId}")]
    public async Task<ActionResult<CockpitTask>> GetTask(string taskId,
        CancellationToken ct = default)
    {
        var task = await _taskService.GetTaskAsync(taskId, ct);
        if (task is null)
            return NotFound();
        return task;
    }

    /// <summary>
    /// Lists all tasks for a project.
    /// </summary>
    [HttpGet("project/{projectId}")]
    public async Task<ActionResult<IReadOnlyList<CockpitTask>>> ListTasksForProject(string projectId,
        CancellationToken ct = default)
    {
        var tasks = await _taskService.ListTasksForProjectAsync(projectId, ct);
        return Ok(tasks);
    }

    /// <summary>
    /// Lists all tasks assigned to an employee.
    /// </summary>
    [HttpGet("employee/{employeeId}")]
    public async Task<ActionResult<IReadOnlyList<CockpitTask>>> ListTasksForEmployee(string employeeId,
        CancellationToken ct = default)
    {
        var tasks = await _taskService.ListTasksForEmployeeAsync(employeeId, ct);
        return Ok(tasks);
    }

    /// <summary>
    /// Assigns a task to an employee.
    /// </summary>
    [HttpPost("{taskId}/assign/{employeeId}")]
    public async Task<ActionResult> AssignTask(string taskId, string employeeId,
        CancellationToken ct = default)
    {
        var assigned = await _taskService.AssignTaskAsync(taskId, employeeId, ct);
        if (!assigned)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Unassigns a task from its employee.
    /// </summary>
    [HttpPost("{taskId}/unassign")]
    public async Task<ActionResult> UnassignTask(string taskId, CancellationToken ct = default)
    {
        var unassigned = await _taskService.UnassignTaskAsync(taskId, ct);
        if (!unassigned)
            return NotFound();
        return NoContent();
    }
}
