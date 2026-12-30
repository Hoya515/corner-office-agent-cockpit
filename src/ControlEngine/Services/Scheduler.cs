namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Task/dependency scheduler. Isolates assignments in worktrees; detects conflicting
/// branch/worktree ownership and requires explicit resolution.
///
/// Dependency semantics:
///   * Dependencies is a JSON array of task IDs (e.g. "[]" or "[\"task-1\",\"task-2\"]").
///   * An empty array or null means no dependencies — the run may start.
///   * A nonempty array means the listed tasks must be resolved (fulfilled) before
///     this run starts. This implementation does not track fulfillment state; any
///     nonempty dependency list blocks the start until the scheduler is wired to a
///     dependency resolver.
///   * A malformed string is treated as unresolved and blocks the start (fail closed).
///
/// Worktree/branch comparisons are case-insensitive to match Windows filesystem and
/// Git branch semantics, where "/tmp/Wt1" and "/tmp/wt1" refer to the same workspace.
///
/// ReconcilePriorRun is explicitly blocked (returns false) until real run-state
/// inspection is implemented; it must not falsely report reconciliation success.
/// </summary>
public sealed class Scheduler
{
    /// <summary>
    /// Evaluates whether a run can start given the task's dependencies and current
    /// worktree/branch ownership state. Returns whether it can proceed and a reason.
    /// </summary>
    public (bool CanStart, string Reason) EvaluateRunStart(CockpitTask task,
        IEnumerable<string> activeWorktrees, IEnumerable<string> activeBranches)
    {
        // Detect conflicting worktree ownership (case-insensitive on Windows).
        if (!string.IsNullOrEmpty(task.Worktree) &&
            activeWorktrees.Any(w => string.Equals(w, task.Worktree, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, $"Worktree '{task.Worktree}' is already in use; conflicting ownership must be resolved explicitly.");
        }

        // Detect conflicting branch ownership (case-insensitive).
        if (!string.IsNullOrEmpty(task.Branch) &&
            activeBranches.Any(b => string.Equals(b, task.Branch, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, $"Branch '{task.Branch}' is already active; conflicting ownership must be resolved explicitly.");
        }

        // Evaluate dependencies. Fail closed: unknown/malformed blocks.
        var deps = ParseDependencies(task.Dependencies);
        if (deps is null)
            return (false, "Task has malformed dependencies; reconcile before starting.");
        if (deps.Count > 0)
            return (false, $"Task has {deps.Count} unresolved dependency(-ies); reconcile before starting.");

        return (true, "Run can start; worktree and branch ownership are clear, dependencies satisfied.");
    }

    /// <summary>
    /// Parses the Dependencies string into a list of task IDs.
    /// Returns null for malformed input, an empty list for no dependencies,
    /// or a nonempty list for unresolved dependencies.
    /// </summary>
    private static List<string>? ParseDependencies(string? dependencies)
    {
        if (string.IsNullOrWhiteSpace(dependencies))
            return new List<string>();

        var trimmed = dependencies.Trim();

        // "[]" or "{}" means no dependencies.
        if (trimmed is "[]" or "{}")
            return new List<string>();

        // Attempt JSON array parse: ["id1","id2"].
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            var inner = trimmed[1..^1].Trim();
            if (inner.Length == 0)
                return new List<string>();

            // Very lightweight JSON string-array parse without a JSON dependency.
            var ids = new List<string>();
            foreach (var part in inner.Split(','))
            {
                var p = part.Trim();
                if (p.Length >= 2 && p.StartsWith('"') && p.EndsWith('"'))
                    ids.Add(p[1..^1]);
                else
                    return null; // malformed
            }
            return ids;
        }

        // Any other nonempty value is treated as an unresolved dependency reference.
        return new List<string> { trimmed };
    }

    /// <summary>
    /// Reconciles a previous run before reassigning a task to a new employee/session.
    /// Preserves the original handoff, worktree, attempt, and audit trail; avoids
    /// concurrent ownership of the same mutable workspace.
    ///
    /// This implementation is explicitly blocked: it returns false until real
    /// run-state inspection (attempt count, audit trail, prior run status) is
    /// implemented. It must not falsely report reconciliation success.
    /// </summary>
    public (bool Reconciled, string Reason) ReconcilePriorRun(string priorRunId,
        string? priorWorktree, string? priorBranch)
    {
        return (false,
            $"Reconciliation for run '{priorRunId}' is not yet implemented; " +
            "run-state inspection, attempt tracking, and audit-trail review are " +
            "required before reassignment. Workspace not released.");
    }
}
