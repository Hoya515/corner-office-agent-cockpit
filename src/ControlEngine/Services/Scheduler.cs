namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Task/dependency scheduler. Isolates assignments in worktrees; detects conflicting
/// branch/worktree ownership and requires explicit resolution.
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
        // Detect conflicting worktree ownership.
        if (!string.IsNullOrEmpty(task.Worktree) &&
            activeWorktrees.Contains(task.Worktree))
        {
            return (false, $"Worktree '{task.Worktree}' is already in use; conflicting ownership must be resolved explicitly.");
        }

        // Detect conflicting branch ownership.
        if (!string.IsNullOrEmpty(task.Branch) &&
            activeBranches.Contains(task.Branch))
        {
            return (false, $"Branch '{task.Branch}' is already active; conflicting ownership must be resolved explicitly.");
        }

        // Dependencies must be reconciled before starting.
        if (!string.IsNullOrEmpty(task.Dependencies))
        {
            return (false, "Task has unresolved dependencies; reconcile before starting.");
        }

        return (true, "Run can start; worktree and branch ownership are clear.");
    }

    /// <summary>
    /// Reconciles a previous run before reassigning a task to a new employee/session.
    /// Preserves the original handoff, worktree, attempt, and audit trail; avoids
    /// concurrent ownership of the same mutable workspace.
    /// </summary>
    public (bool Reconciled, string Reason) ReconcilePriorRun(string priorRunId,
        string? priorWorktree, string? priorBranch)
    {
        // In Phase 0 this is a placeholder: real reconciliation checks run state,
        // attempts, and audit trail before permitting reassignment.
        var notes = new List<string>();
        if (!string.IsNullOrEmpty(priorWorktree))
            notes.Add($"prior worktree '{priorWorktree}' released");
        if (!string.IsNullOrEmpty(priorBranch))
            notes.Add($"prior branch '{priorBranch}' released");

        return (true, string.Join("; ", notes) ?? "no prior workspace to reconcile");
    }
}
