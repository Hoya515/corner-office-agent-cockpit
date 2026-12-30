using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class SchedulerTests
{
    private readonly Scheduler _scheduler = new();

    [Fact]
    public void Run_can_start_when_worktree_and_branch_are_clear()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Worktree = "/tmp/wt1",
            Branch = "feature/abc"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            new[] { "/tmp/wt2" }, new[] { "feature/def" });

        Assert.True(canStart);
        Assert.Contains("clear", reason);
    }

    [Fact]
    public void Run_blocked_when_worktree_conflicts_case_insensitive()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Worktree = "/tmp/Wt1"
        };

        // Case-insensitive match: "/tmp/wt1" conflicts with "/tmp/Wt1".
        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            new[] { "/tmp/wt1" }, Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("already in use", reason);
    }

    [Fact]
    public void Run_blocked_when_branch_conflicts_case_insensitive()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Branch = "Feature/ABC"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), new[] { "feature/abc" });

        Assert.False(canStart);
        Assert.Contains("already active", reason);
    }

    [Fact]
    public void Empty_dependencies_are_satisfied()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "[]"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>());

        Assert.True(canStart);
        Assert.Contains("dependencies satisfied", reason);
    }

    [Fact]
    public void Whitespace_or_null_dependencies_are_satisfied()
    {
        var task1 = new CockpitTask { TaskId = "t1", ProjectId = "p1", Dependencies = null };
        var (canStart1, _) = _scheduler.EvaluateRunStart(task1,
            Array.Empty<string>(), Array.Empty<string>());
        Assert.True(canStart1);

        var task2 = new CockpitTask { TaskId = "t2", ProjectId = "p1", Dependencies = "   " };
        var (canStart2, _) = _scheduler.EvaluateRunStart(task2,
            Array.Empty<string>(), Array.Empty<string>());
        Assert.True(canStart2);
    }

    [Fact]
    public void Nonempty_dependency_list_blocks_until_resolved()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "[\"task-0\"]"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("unresolved", reason);
    }

    [Fact]
    public void Unknown_dependency_reference_is_treated_as_unresolved()
    {
        // A plain string that isn't a JSON array is treated as a single unresolved
        // dependency reference — fail closed.
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "not-json"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("unresolved", reason);
    }

    [Fact]
    public void Malformed_json_array_fail_closed()
    {
        // Starts with '[' but is not a valid string array → malformed → denied.
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "[\"task-0\", bad]"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("malformed", reason);
    }

    [Fact]
    public void Reconcile_prior_run_is_explicitly_blocked()
    {
        var (reconciled, reason) = _scheduler.ReconcilePriorRun("run-1",
            "/tmp/wt1", "feature/abc");

        Assert.False(reconciled);
        Assert.Contains("not yet implemented", reason);
        Assert.Contains("not released", reason);
    }
}
