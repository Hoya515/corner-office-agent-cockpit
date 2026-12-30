using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace CornerOffice.Cockpit.Engine.Controllers;

/// <summary>
/// Run lifecycle endpoints. A run is a single execution of a task, isolated in a
/// worktree with its own audit trail. Head SHA supports exact-head QA verification.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class RunsController : ControllerBase
{
    private readonly RunService _runService;

    public RunsController(RunService runService) => _runService = runService;

    /// <summary>
    /// Creates a new run.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<string>> CreateRun([FromBody] Run run,
        CancellationToken ct = default)
    {
        var id = await _runService.CreateRunAsync(run, ct);
        return CreatedAtAction(nameof(GetRun), new { runId = id }, id);
    }

    /// <summary>
    /// Gets a run by ID.
    /// </summary>
    [HttpGet("{runId}")]
    public async Task<ActionResult<Run>> GetRun(string runId,
        CancellationToken ct = default)
    {
        var run = await _runService.GetRunAsync(runId, ct);
        if (run is null)
            return NotFound();
        return run;
    }

    /// <summary>
    /// Lists all runs for a task.
    /// </summary>
    [HttpGet("task/{taskId}")]
    public async Task<ActionResult<IReadOnlyList<Run>>> ListRunsForTask(string taskId,
        CancellationToken ct = default)
    {
        var runs = await _runService.ListRunsForTaskAsync(taskId, ct);
        return Ok(runs);
    }

    /// <summary>
    /// Lists all active runs (not yet ended).
    /// </summary>
    [HttpGet("active")]
    public async Task<ActionResult<IReadOnlyList<Run>>> ListActiveRuns(CancellationToken ct = default)
    {
        var runs = await _runService.ListActiveRunsAsync(ct);
        return Ok(runs);
    }

    /// <summary>
    /// Updates a run's head SHA, branch, worktree, and/or status light.
    /// </summary>
    [HttpPut("{runId}")]
    public async Task<ActionResult> UpdateRun(string runId,
        [FromBody] RunUpdateRequest request, CancellationToken ct = default)
    {
        var updated = await _runService.UpdateRunAsync(runId,
            request.HeadSha, request.Branch, request.Worktree, request.StatusLight, ct);
        if (!updated)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Ends a run.
    /// </summary>
    [HttpPost("{runId}/end")]
    public async Task<ActionResult> EndRun(string runId, CancellationToken ct = default)
    {
        var ended = await _runService.EndRunAsync(runId, ct);
        if (!ended)
            return NotFound();
        return NoContent();
    }
}

/// <summary>
/// Request body for updating a run.
/// </summary>
public sealed class RunUpdateRequest
{
    public string? HeadSha { get; set; }
    public string? Branch { get; set; }
    public string? Worktree { get; set; }
    public StatusLight? StatusLight { get; set; }
}
