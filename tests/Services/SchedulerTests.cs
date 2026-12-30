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
    public void Run_blocked_when_worktree_conflicts()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Worktree = "/tmp/wt1"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            new[] { "/tmp/wt1" }, Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("already in use", reason);
    }

    [Fact]
    public void Run_blocked_when_branch_conflicts()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Branch = "feature/abc"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), new[] { "feature/abc" });

        Assert.False(canStart);
        Assert.Contains("already active", reason);
    }

    [Fact]
    public void Run_blocked_when_dependencies_unresolved()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "task-0"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("dependencies", reason);
    }

    [Fact]
    public void Reconcile_prior_run_releases_workspace()
    {
        var (reconciled, reason) = _scheduler.ReconcilePriorRun("run-1",
            "/tmp/wt1", "feature/abc");

        Assert.True(reconciled);
        Assert.Contains("/tmp/wt1", reason);
        Assert.Contains("feature/abc", reason);
    }
}
