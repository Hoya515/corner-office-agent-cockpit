namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Task/dependency scheduler. Isolates assignments in worktrees; detects conflicting
/// branch/worktree ownership and requires explicit resolution.
///
/// Worktree ownership guarantees:
///   * Paths are canonicalized before comparison (relative paths resolved against a
///     base root, dot segments collapsed, drive-letter case normalized, trailing
///     separators trimmed) so different spellings of the same workspace conflict.
///   * Reservations are atomic in the database: worktree_reservations.worktree_path
///     is UNIQUE, so two schedulers cannot reserve the same workspace for different
///     tasks at the same time.
///   * A run starts only when its dependencies are fulfilled (passed in as fulfilled
///     dependency IDs); otherwise it blocks, fail closed.
///
/// Dependency semantics:
///   * Dependencies is a JSON array of task IDs (e.g. "[]" or "[\"task-1\",\"task-2\"]").
///   * An empty array or null means no dependencies — the run may start.
///   * A nonempty array blocks until every listed task id appears in
///     fulfilledDependencyIds (unknown dependencies never fulfill).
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
    private readonly OfficeDatabase? _db;

    public Scheduler(OfficeDatabase? db = null) => _db = db;

    /// <summary>
    /// Canonicalizes a worktree path so different spellings of the same workspace
    /// compare equal: relative paths are resolved against baseRoot (or the current
    /// directory when null), dot segments are collapsed, drive-letter case is
    /// normalized on Windows, trailing separators are trimmed, and extended-length
    /// path notation (\\?\\) is resolved to a consistent identity (R2-008).
    ///
    /// Extended-length and device-namespace prefixes are stripped before
    /// normalization so that different spellings of the same workspace resolve
    /// identically. Paths that cannot be resolved to a safe, normal filesystem
    /// identity (device names, volume GUID paths without a drive letter,
    /// unresolved aliases) are rejected rather than masked.
    /// </summary>
    public static string CanonicalizeWorktreePath(string path, string? baseRoot = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Worktree path must not be empty.", nameof(path));

        var normalized = path.Trim();

        // R2-008: Reject the local device namespace prefix "\\.\" — these are not
        // normal filesystem paths and cannot be safely canonicalized.
        if (normalized.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new ArgumentException(
                $"Worktree path uses the device namespace prefix '\\.\\', which is not a normal filesystem path: {path}",
                nameof(path));

        // Normalize extended UNC before the general extended-length prefix.
        if (normalized.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            normalized = @"\\" + normalized[8..];
        else if (normalized.StartsWith(@"\\?\", StringComparison.Ordinal))
            normalized = normalized[4..];

        if (normalized.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Unresolved volume GUID worktree paths are unsupported.", nameof(path));

        if (!Path.IsPathRooted(normalized))
        {
            var root = string.IsNullOrEmpty(baseRoot) ? Environment.CurrentDirectory : baseRoot;
            normalized = Path.Combine(root, normalized);
        }

        // GetFullPath collapses "." and ".." segments and normalizes separators.
        string full = string.Empty;
        try
        {
            full = Path.GetFullPath(normalized);
        }
        catch (Exception ex)
        {
            // R2-008: Reject paths that cannot be resolved — do not mask with a
            // sentinel. Invalid characters, malformed paths, or unresolvable
            // aliases propagate so the caller must address them explicitly.
            throw new ArgumentException(
                $"Worktree path cannot be resolved: {path}", nameof(path), ex);
        }

        // Trim trailing directory separators, but keep a root separator ("C:\", "/").
        while (full.Length > 1 && full.EndsWith(Path.DirectorySeparatorChar) &&
               !(full.Length > 2 && full[^2] == Path.VolumeSeparatorChar))
            full = full[0..^1];

        // Windows: normalize drive-letter case ("c:\Foo" == "C:\Foo").
        if (OperatingSystem.IsWindows() && full.Length >= 2 && full[1] == Path.VolumeSeparatorChar)
            full = char.ToUpperInvariant(full[0]) + full[1..];

        // Windows: normalize UNC share case ("\\server\share" == "\\SERVER\share").
        if (OperatingSystem.IsWindows() && full.Length > 2 && full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var uncParts = full.AsSpan(2);
            var firstSeparator = uncParts.IndexOf(Path.DirectorySeparatorChar);
            if (firstSeparator > 0)
            {
                var server = uncParts.Slice(0, firstSeparator).ToString();
                var rest = uncParts.Slice(firstSeparator).ToString();
                full = @"\\" + server.ToUpperInvariant() + rest;
            }
        }

        return full;
    }

    /// <summary>
    /// Evaluates whether a run can start given the task's dependencies and current
    /// worktree/branch ownership state. Returns whether it can proceed and a reason.
    /// Worktree paths are canonicalized before comparison.
    /// </summary>
    public (bool CanStart, string Reason) EvaluateRunStart(CockpitTask task,
        IEnumerable<string> activeWorktrees, IEnumerable<string> activeBranches,
        IEnumerable<string>? fulfilledDependencyIds = null)
    {
        var canonicalWorktree = CanonicalizeTaskWorktree(task);

        // Detect conflicting worktree ownership (case-insensitive on Windows).
        foreach (var active in activeWorktrees)
        {
            if (string.IsNullOrEmpty(active)) continue;
            string canonicalActive;
            try { canonicalActive = CanonicalizeWorktreePath(active); }
            catch (ArgumentException) { return (false, "An active worktree identity could not be established; dispatch blocked."); }
            if (string.Equals(canonicalWorktree, canonicalActive, StringComparison.OrdinalIgnoreCase))
            {
                return (false,
                    $"Worktree '{task.Worktree}' is already in use; conflicting ownership must be resolved explicitly.");
            }
        }

        // Detect conflicting branch ownership (case-insensitive, trimmed).
        if (!string.IsNullOrEmpty(task.Branch))
        {
            var canonicalBranch = CanonicalizeBranchName(task.Branch);
            foreach (var active in activeBranches)
            {
                if (string.IsNullOrEmpty(active)) continue;
                if (string.Equals(CanonicalizeBranchName(active), canonicalBranch,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return (false,
                        $"Branch '{task.Branch}' is already active; conflicting ownership must be resolved explicitly.");
                }
            }
        }

        // Evaluate dependencies. Fail closed: unfulfilled or malformed blocks.
        var deps = ParseDependencies(task.Dependencies);
        if (deps is null)
            return (false, "Task has malformed dependencies; reconcile before starting.");
        var fulfilled = fulfilledDependencyIds is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : fulfilledDependencyIds.Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        var unfulfilled = deps.Where(id => !fulfilled.Contains(id)).ToList();
        if (unfulfilled.Count > 0)
            return (false,
                $"Task has {unfulfilled.Count} unfulfilled dependency(-ies); reconcile before starting.");

        return (true, "Run can start; worktree and branch ownership are clear, dependencies satisfied.");
    }

    private string? CanonicalizeTaskWorktree(CockpitTask task)
    {
        if (task.Worktree == null)
            return null; // no worktree assigned — valid

        if (string.IsNullOrWhiteSpace(task.Worktree))
        {
            // R2-008: Reject empty or whitespace-only worktree paths — do not mask them.
            throw new ArgumentException("Worktree path must not be empty.", nameof(task.Worktree));
        }

        // R2-008: Reject invalid worktree paths — do not mask them with a
        // sentinel. Canonicalization failures (invalid characters, malformed
        // paths) propagate so the caller must address them explicitly.
        return CanonicalizeWorktreePath(task.Worktree);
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
    /// Atomically reserves a canonical worktree path for a task. Returns true when
    /// the reservation was created; false when the path (or the task) already holds
    /// an active reservation. The UNIQUE constraint on worktree_path is the
    /// arbitration point, so concurrent callers cannot both succeed.
    /// Requires an OfficeDatabase; throws InvalidOperationException without one.
    /// </summary>
    public async Task<(bool Reserved, string Reason)> ReserveWorktreeAsync(string taskId,
        string worktreePath, CancellationToken ct = default)
    {
        if (_db is null)
            throw new InvalidOperationException(
                "Scheduler was constructed without an OfficeDatabase; worktree reservations require one.");

        if (string.IsNullOrWhiteSpace(taskId))
            throw new ArgumentException("Task id must not be empty.", nameof(taskId));

        var canonical = CanonicalizeWorktreePath(worktreePath);
        var reservationId = Guid.NewGuid().ToString("N");
        var now = ToUtcString(DateTimeOffset.UtcNow);

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO worktree_reservations
    (reservation_id, task_id, worktree_path, reserved_at)
VALUES (@id, @taskId, @path, @now)";
        cmd.Parameters.AddWithValue("@id", reservationId);
        cmd.Parameters.AddWithValue("@taskId", taskId);
        cmd.Parameters.AddWithValue("@path", canonical);
        cmd.Parameters.AddWithValue("@now", now);

        var rows = await cmd.ExecuteNonQueryAsync(ct);
        if (rows == 1)
            return (true, $"Worktree '{canonical}' reserved for task '{taskId}'.");

        return (false,
            $"Worktree '{canonical}' is already reserved by another task; conflicting ownership must be resolved explicitly.");
    }

    /// <summary>
    /// Releases a task's active worktree reservation, if any. Returns true when a
    /// reservation was released.
    /// </summary>
    public async Task<bool> ReleaseWorktreeAsync(string taskId, CancellationToken ct = default)
    {
        if (_db is null)
            throw new InvalidOperationException(
                "Scheduler was constructed without an OfficeDatabase; worktree reservations require one.");

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE worktree_reservations
SET released_at = @now
WHERE task_id = @taskId AND released_at IS NULL";
        cmd.Parameters.AddWithValue("@now", ToUtcString(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("@taskId", taskId);

        return (await cmd.ExecuteNonQueryAsync(ct)) > 0;
    }

    /// <summary>
    /// Returns all worktree paths with an active (unreleased) reservation, suitable
    /// for feeding activeWorktrees into EvaluateRunStart.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListActiveReservationsAsync(CancellationToken ct = default)
    {
        var results = new List<string>();
        if (_db is null) return results;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT worktree_path
FROM worktree_reservations
WHERE released_at IS NULL
ORDER BY reserved_at ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(reader.GetString(0));
        return results;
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

    /// <summary>
    /// Normalizes a DateTimeOffset to UTC before serializing as ISO-8601 text.
    /// </summary>
    /// <summary>
    /// Canonicalizes a branch name for comparison: trims whitespace and
    /// normalizes case. Git branch names are case-sensitive on most systems,
    /// but comparisons are case-insensitive to match Windows filesystem and
    /// Git branch semantics.
    /// </summary>
    private static string CanonicalizeBranchName(string branch) =>
        branch.Trim();

    private static string ToUtcString(DateTimeOffset dto) =>
        dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");
}
