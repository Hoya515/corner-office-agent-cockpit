namespace CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// An employee (agent). Stable employee ID is separate from execution session IDs,
/// project IDs, and task/run IDs.
/// </summary>
public sealed class Employee
{
    public string EmployeeId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public Role Role { get; init; }
    public string? AvatarHint { get; init; } // subtle avatar, avoiding cute anthropomorphism
    public DateTimeOffset HiredOn { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool IsArchived { get; set; }

    public string RoleTitle => string.IsNullOrEmpty(Title) ? Role.Title() : Title;
}

/// <summary>
/// A project maps to a department and may link a canonical GitHub repository, working
/// root, roadmap, policies, budget, documentation, and assigned employees. Project
/// selection scopes tasks, agent events, permissions, and credentials.
/// </summary>
public sealed class Project
{
    public string ProjectId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string? CanonicalRepository { get; init; } // GitHub repo identity
    public string? WorkingRoot { get; init; }
    public string? Roadmap { get; init; }
    public string? Policies { get; init; }
    public decimal? Budget { get; init; }
    public bool IsArchived { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A provider adapter exposes observed capabilities and version, identity, health,
/// available operations, and safe failure semantics.
/// </summary>
public sealed class Provider
{
    public string ProviderId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty; // e.g. "Claude Code", "GitHub"
    public string Version { get; init; } = string.Empty; // pinned upstream version/commit
    public ProviderCapability Capabilities { get; init; }
    public bool Healthy { get; init; }
    public DateTimeOffset LastSeen { get; init; } = DateTimeOffset.UtcNow;
    public string? HealthNote { get; init; }
}

/// <summary>
/// An execution session, linking an employee to a project for a run of work.
/// Session IDs are stable and separate from employee/project/task/run IDs.
/// </summary>
public sealed class Session
{
    public string SessionId { get; init; } = string.Empty;
    public string EmployeeId { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; init; }
    public string? CurrentTask { get; init; }
    public StatusLight StatusLight { get; init; } = StatusLight.Gray;
}

/// <summary>
/// A unit of work within a project, scoped to tasks/agent events/permissions/credentials.
/// </summary>
public sealed class CockpitTask
{
    public string TaskId { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public string? AssignedEmployeeId { get; init; }
    public string? Dependencies { get; init; } // serialized task dependency ids
    public string? Goal { get; init; }
    public string? Scope { get; init; }
    public string? AcceptanceCriteria { get; init; }
    public string? Risk { get; init; }
    public string? RequiredOwnerDecisions { get; init; }
    public string? Branch { get; init; }
    public string? Worktree { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A single run of a task, isolated in a worktree with its own audit trail.
/// </summary>
public sealed class Run
{
    public string RunId { get; init; } = string.Empty;
    public string TaskId { get; init; } = string.Empty;
    public string SessionId { get; init; } = string.Empty;
    public string? HeadSha { get; init; } // exact head SHA for QA verification
    public string? Branch { get; init; }
    public string? Worktree { get; init; }
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; init; }
    public StatusLight StatusLight { get; init; } = StatusLight.Gray;
}

/// <summary>
/// A telemetry event captured from the observe layer (Agents Observe hooks → SQLite).
/// Events are treated as untrusted; never treated as executable control instructions.
/// </summary>
public sealed class Event
{
    public string EventId { get; init; } = string.Empty;
    public string SessionId { get; init; } = string.Empty;
    public string EmployeeId { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty; // e.g. "tool_call", "file_edit", "decision"
    public string? Payload { get; init; } // JSON, treated as untrusted
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public long Cursor { get; init; } // persistent event cursor for deduplication/reconciliation
}

/// <summary>
/// A boss stamp decision: APPROVED / REJECTED / NEEDS REVISION. Immutable record:
/// actor, UTC timestamp, comment, target type, immutable target revision/operation
/// fingerprint, outcome. Failed delivery remains actionable.
/// </summary>
public sealed class ApprovalRequest
{
    public string ApprovalId { get; init; } = string.Empty;
    public string TargetType { get; init; } = string.Empty; // task, pr, tool_call, command
    public string TargetId { get; init; } = string.Empty;
    public string TargetRevisionFingerprint { get; init; } = string.Empty; // invalidates on newer revisions
    public string RequestedBy { get; init; } = string.Empty; // employee/session requesting
    public string? Description { get; init; }
    public string? RiskEvidence { get; init; }
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// The recorded decision (stamp) on an approval request.
/// </summary>
public sealed class Decision
{
    public string DecisionId { get; init; } = string.Empty;
    public string ApprovalId { get; init; } = string.Empty;
    public string Actor { get; init; } = string.Empty; // the boss
    public StampOutcome Outcome { get; init; }
    public string? Comment { get; init; } // marginalia note on REJECTED / NEEDS REVISION
    public DateTimeOffset DecidedAt { get; init; } = DateTimeOffset.UtcNow;
    public string? DispatchStatus { get; init; } // filed only on verified completion
    public string? VerifiedOutcome { get; init; }
}

/// <summary>
/// Typed execution state of a durable command. Intermediate states
/// (dispatched, acknowledged) are never reported as success — only
/// Verified is a terminal success state, which prevents fake success.
/// </summary>
public enum CommandStatus
{
    Queued,      // enqueued, awaiting a claim
    Claimed,     // leased to a worker; external effect may or may not have happened
    Dispatched,  // handed to the external system; effect in flight
    Acknowledged,// external system acknowledged receipt
    Verified,    // terminal success: effect verified complete
    Failed,      // terminal failure: effect did not succeed
    Expired,     // expires_at passed before completion
    Uncertain,   // outcome unknown: a non-idempotent claim lapsed; operator
                 // reconciliation required before any retry (no auto-retry)
    Unsupported, // terminal: the provider cannot perform this operation
}

/// <summary>
/// Explicitly typed command execution result. Replaces string-based outcome
/// inference — callers must explicitly report success or failure rather than
/// relying on message text parsing (R2-004).
/// </summary>
public enum CommandExecutionResult
{
    Success,  // caller explicitly reports the external effect succeeded
    Failure   // caller explicitly reports the external effect failed
}

/// <summary>
/// A durable command: unique id, expiration, preconditions. Retry only safely idempotent
/// operations; reconcile uncertain outcomes before reissuing.
/// </summary>
public sealed class Command
{
    public string CommandId { get; init; } = string.Empty;
    public string TargetType { get; init; } = string.Empty;
    public string TargetId { get; init; } = string.Empty;
    public string Operation { get; init; } = string.Empty;
    public string? Payload { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public string? Preconditions { get; init; }
    public bool IsIdempotent { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    // Claim/lease state (populated when read from the queue after claim)
    public CommandStatus Status { get; init; } = CommandStatus.Queued;
    public string? ClaimedBy { get; init; }
    public DateTimeOffset? ClaimedAt { get; init; }
    public string? ClaimToken { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public string? Outcome { get; init; }
}

/// <summary>
/// Measured usage and labeled estimates for accounting/reporting.
/// </summary>
public sealed class UsageRecord
{
    public string UsageId { get; init; } = string.Empty;
    public string EmployeeId { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public DateTimeOffset RecordedAt { get; init; } = DateTimeOffset.UtcNow;
}
