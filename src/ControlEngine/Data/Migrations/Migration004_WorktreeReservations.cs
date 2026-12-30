namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 4: Worktree ownership reservations.
///
/// Workspaces are assigned to tasks through atomic reservations keyed on the
/// canonical worktree path, so two schedulers can never simultaneously assign
/// the same worktree to different tasks. Paths are canonicalized before they are
/// stored or compared (see Scheduler.CanonicalizeWorktreePath).
/// </summary>
public sealed class Migration004_WorktreeReservations : IMigration
{
    public long Version => 4;
    public string Name => "WorktreeReservations";

    public string UpSql => @"
CREATE TABLE IF NOT EXISTS worktree_reservations (
    reservation_id TEXT PRIMARY KEY,
    task_id TEXT NOT NULL UNIQUE,
    worktree_path TEXT NOT NULL COLLATE NOCASE,
    reserved_at TEXT NOT NULL DEFAULT (datetime('now')),
    released_at TEXT
);

CREATE INDEX IF NOT EXISTS ix_worktree_reservations_task
    ON worktree_reservations(task_id);
-- Uniqueness applies only to active reservations; released workspaces can be
-- re-reserved by another task. History rows are preserved for audit.
CREATE UNIQUE INDEX IF NOT EXISTS ix_worktree_reservations_active
    ON worktree_reservations(worktree_path) WHERE released_at IS NULL;

-- Cursor uniqueness per session makes atomic cursor allocation bulletproof: two
-- concurrent appends can never both be assigned the same cursor for the same
-- session. The EventStore retries on a uniqueness violation.
CREATE UNIQUE INDEX IF NOT EXISTS ix_events_session_cursor_unique
    ON events(session_id, cursor);
";

    public string? DownSql => @"
DROP TABLE IF EXISTS worktree_reservations;
";
}
