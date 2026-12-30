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
        Assert.Contains("unfulfilled", reason);
    }

    [Fact]
    public void Unknown_dependency_reference_is_treated_as_unfulfilled()
    {
        // A plain string that isn't a JSON array is treated as a single unfulfilled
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
        Assert.Contains("unfulfilled", reason);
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

    [Fact]
    public void Canonicalize_collapses_dot_segments()
    {
        var canonical = Scheduler.CanonicalizeWorktreePath("/tmp/proj/../wt1");
        Assert.Equal(Scheduler.CanonicalizeWorktreePath("/tmp/wt1"), canonical);
    }

    [Fact]
    public void Canonicalize_trims_trailing_separator()
    {
        var canonical = Scheduler.CanonicalizeWorktreePath("/tmp/wt1/");
        Assert.Equal(Scheduler.CanonicalizeWorktreePath("/tmp/wt1"), canonical);
    }

    [Fact]
    public void Canonicalize_resolves_relative_path_against_current_directory()
    {
        var canonical = Scheduler.CanonicalizeWorktreePath("wt1");
        Assert.True(Path.IsPathRooted(canonical));
        Assert.EndsWith(Path.Combine("wt1"), canonical);
    }

    [Fact]
    public void Canonicalize_normalizes_windows_drive_case()
    {
        if (!OperatingSystem.IsWindows()) return; // drive-letter normalization is Windows-specific

        var canonical = Scheduler.CanonicalizeWorktreePath("c:\\foo\\bar");
        Assert.Equal("C:\\foo\\bar", canonical);
    }

    [Fact]
    public void Run_blocked_when_worktree_paths_spell_same_workspace_differently()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Worktree = "/tmp/proj/../Wt1"
        };

        // Active worktree "/tmp/wt1" is the same workspace after canonicalization.
        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            new[] { "/tmp/wt1" }, Array.Empty<string>());

        Assert.False(canStart);
        Assert.Contains("already in use", reason);
    }

    [Fact]
    public void Run_starts_when_dependencies_are_fulfilled()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "[\"task-0\",\"task-0b\"]"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>(),
            new[] { "task-0", "task-0b" });

        Assert.True(canStart);
        Assert.Contains("dependencies satisfied", reason);
    }

    [Fact]
    public void Run_blocked_when_dependency_is_not_fulfilled()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Dependencies = "[\"task-0\"]"
        };

        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), Array.Empty<string>(),
            new[] { "task-other" });

        Assert.False(canStart);
        Assert.Contains("unfulfilled", reason);
    }

    // R2-008: Reject invalid worktree paths — do not mask them with a sentinel.

    [Fact]
    public void Invalid_worktree_path_is_rejected()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Worktree = "\0invalid\0path" // contains null characters — invalid on Windows
        };

        Assert.Throws<ArgumentException>(() =>
            _scheduler.EvaluateRunStart(task, Array.Empty<string>(), Array.Empty<string>()));
    }

    [Fact]
    public void Empty_worktree_path_is_rejected()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Worktree = ""
        };

        Assert.Throws<ArgumentException>(() =>
            _scheduler.EvaluateRunStart(task, Array.Empty<string>(), Array.Empty<string>()));
    }

    [Fact]
    public void Run_blocked_when_branch_names_differ_only_by_whitespace()
    {
        var task = new CockpitTask
        {
            TaskId = "task-1",
            ProjectId = "proj-1",
            Branch = " feature/abc " // leading/trailing whitespace — canonicalized to "feature/abc"
        };

        // Active branch "feature/abc" conflicts after trimming.
        var (canStart, reason) = _scheduler.EvaluateRunStart(task,
            Array.Empty<string>(), new[] { "feature/abc" });

        Assert.False(canStart);
        Assert.Contains("already active", reason);
    }
}
