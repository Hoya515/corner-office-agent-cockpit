using CornerOffice.Cockpit.Engine.Services;
using Microsoft.AspNetCore.Mvc;

namespace CornerOffice.Cockpit.Engine.Controllers;

/// <summary>
/// Recovery endpoints for event cursor recovery, out-of-order reconciliation,
/// and post-restart command reconciliation.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class RecoveryController : ControllerBase
{
    private readonly RecoveryService _recoveryService;

    public RecoveryController(RecoveryService recoveryService) => _recoveryService = recoveryService;

    /// <summary>
    /// Gets the current cursor position for a session (recovery point after restart).
    /// </summary>
    [HttpGet("session/{sessionId}/cursor")]
    public async Task<ActionResult<long>> GetSessionCursor(string sessionId,
        CancellationToken ct = default)
    {
        var cursor = await _recoveryService.GetSessionCursorAsync(sessionId, ct);
        return Ok(cursor);
    }

    /// <summary>
    /// Replays events since the given cursor for a session.
    /// </summary>
    [HttpGet("session/{sessionId}/events")]
    public async Task<ActionResult<IReadOnlyList<CornerOffice.Cockpit.Shared.Models.Event>>>
        ReplayEvents(string sessionId, long afterCursor = 0, CancellationToken ct = default)
    {
        var events = await _recoveryService.ReplayEventsSinceAsync(sessionId, afterCursor, ct);
        return Ok(events);
    }

    /// <summary>
    /// Detects cursor gaps for a session (potentially missed events).
    /// </summary>
    [HttpGet("session/{sessionId}/gaps")]
    public async Task<ActionResult<IReadOnlyList<(long Cursor, long NextCursor)>>>
        DetectCursorGaps(string sessionId, CancellationToken ct = default)
    {
        var gaps = await _recoveryService.DetectCursorGapsAsync(sessionId, ct);
        return Ok(gaps);
    }

    /// <summary>
    /// Checks whether a session appears stale (no events within the threshold).
    /// </summary>
    [HttpGet("session/{sessionId}/stale")]
    public async Task<ActionResult<bool>> IsSessionStale(string sessionId,
        int staleMinutes = 30, CancellationToken ct = default)
    {
        var stale = await _recoveryService.IsSessionStaleAsync(sessionId,
            TimeSpan.FromMinutes(staleMinutes), ct);
        return Ok(stale);
    }

    /// <summary>
    /// Gets a recovery summary for a session.
    /// </summary>
    [HttpGet("session/{sessionId}/summary")]
    public async Task<ActionResult<CornerOffice.Cockpit.Engine.Services.SessionRecoverySummary>>
        GetRecoverySummary(string sessionId, int staleMinutes = 30,
        CancellationToken ct = default)
    {
        var summary = await _recoveryService.GetRecoverySummaryAsync(sessionId,
            TimeSpan.FromMinutes(staleMinutes), ct);
        return Ok(summary);
    }

    /// <summary>
    /// Checks whether an approval request is stale (fail closed for unknown IDs).
    /// </summary>
    [HttpGet("approval/{approvalId}/stale")]
    public async Task<ActionResult<bool>> CheckApprovalStaleness(string approvalId,
        CancellationToken ct = default)
    {
        var stale = await _recoveryService.CheckApprovalStalenessAsync(approvalId, ct);
        return Ok(stale);
    }

    /// <summary>
    /// Lists commands needing operator reconciliation (non-idempotent expired claims).
    /// </summary>
    [HttpGet("commands/needing-reconciliation")]
    public async Task<ActionResult<IReadOnlyList<CornerOffice.Cockpit.Shared.Models.Command>>>
        ListCommandsNeedingReconciliation(CancellationToken ct = default)
    {
        var commands = await _recoveryService.ListCommandsNeedingReconciliationAsync(ct);
        return Ok(commands);
    }

    /// <summary>
    /// Safely retries idempotent expired claims.
    /// </summary>
    [HttpPost("commands/retry-idempotent")]
    public async Task<ActionResult<IReadOnlyList<CornerOffice.Cockpit.Shared.Models.Command>>>
        RetryIdempotentExpiredClaims(CancellationToken ct = default)
    {
        var commands = await _recoveryService.RetryIdempotentExpiredClaimsAsync(ct);
        return Ok(commands);
    }

    /// <summary>
    /// Reconciles all commands after restart: separates safe-to-retry (idempotent)
    /// from needs-operator-review (non-idempotent).
    /// </summary>
    [HttpPost("commands/reconcile-after-restart")]
    public async Task<ActionResult<CornerOffice.Cockpit.Engine.Services.CommandReconciliationResult>>
        ReconcileAfterRestart(CancellationToken ct = default)
    {
        var result = await _recoveryService.ReconcileAfterRestartAsync(ct);
        return Ok(result);
    }
}
