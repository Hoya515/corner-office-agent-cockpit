using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace CornerOffice.Cockpit.Engine.Controllers;

/// <summary>
/// Session lifecycle endpoints. Sessions link an employee to a project for a run
/// of work. Status lights track the employee's current state.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class SessionsController : ControllerBase
{
    private readonly SessionService _sessionService;

    public SessionsController(SessionService sessionService) => _sessionService = sessionService;

    /// <summary>
    /// Creates a new session linking an employee to a project.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<string>> CreateSession([FromBody] Session session,
        CancellationToken ct = default)
    {
        var id = await _sessionService.CreateSessionAsync(session, ct);
        return CreatedAtAction(nameof(GetSession), new { sessionId = id }, id);
    }

    /// <summary>
    /// Gets a session by ID.
    /// </summary>
    [HttpGet("{sessionId}")]
    public async Task<ActionResult<Session>> GetSession(string sessionId,
        CancellationToken ct = default)
    {
        var session = await _sessionService.GetSessionAsync(sessionId, ct);
        if (session is null)
            return NotFound();
        return session;
    }

    /// <summary>
    /// Lists all sessions for an employee.
    /// </summary>
    [HttpGet("employee/{employeeId}")]
    public async Task<ActionResult<IReadOnlyList<Session>>> ListSessionsForEmployee(string employeeId,
        CancellationToken ct = default)
    {
        var sessions = await _sessionService.ListSessionsForEmployeeAsync(employeeId, ct);
        return Ok(sessions);
    }

    /// <summary>
    /// Lists all sessions for a project.
    /// </summary>
    [HttpGet("project/{projectId}")]
    public async Task<ActionResult<IReadOnlyList<Session>>> ListSessionsForProject(string projectId,
        CancellationToken ct = default)
    {
        var sessions = await _sessionService.ListSessionsForProjectAsync(projectId, ct);
        return Ok(sessions);
    }

    /// <summary>
    /// Lists all active sessions (not yet ended).
    /// </summary>
    [HttpGet("active")]
    public async Task<ActionResult<IReadOnlyList<Session>>> ListActiveSessions(CancellationToken ct = default)
    {
        var sessions = await _sessionService.ListActiveSessionsAsync(ct);
        return Ok(sessions);
    }

    /// <summary>
    /// Updates a session's current task and/or status light.
    /// </summary>
    [HttpPut("{sessionId}")]
    public async Task<ActionResult> UpdateSession(string sessionId,
        [FromBody] SessionUpdateRequest request, CancellationToken ct = default)
    {
        var updated = await _sessionService.UpdateSessionAsync(sessionId,
            request.CurrentTask, request.StatusLight, ct);
        if (!updated)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Ends a session.
    /// </summary>
    [HttpPost("{sessionId}/end")]
    public async Task<ActionResult> EndSession(string sessionId, CancellationToken ct = default)
    {
        var ended = await _sessionService.EndSessionAsync(sessionId, ct);
        if (!ended)
            return NotFound();
        return NoContent();
    }
}

/// <summary>
/// Request body for updating a session.
/// </summary>
public sealed class SessionUpdateRequest
{
    public string? CurrentTask { get; set; }
    public StatusLight? StatusLight { get; set; }
}
