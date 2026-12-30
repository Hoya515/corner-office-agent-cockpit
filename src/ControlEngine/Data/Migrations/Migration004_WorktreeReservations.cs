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
    task_id TEXT NOT NULL,
    worktree_path TEXT NOT NULL COLLATE NOCASE,
    reserved_at TEXT NOT NULL DEFAULT (datetime('now')),
    released_at TEXT
);

CREATE INDEX IF NOT EXISTS ix_worktree_reservations_task
    ON worktree_reservations(task_id);
-- A task may hold at most one active reservation; released reservations are
-- historical and do not block re-acquisition. The active-only partial unique
-- index on worktree_path prevents double-booking the same workspace.
CREATE UNIQUE INDEX IF NOT EXISTS ix_worktree_reservations_active_task
    ON worktree_reservations(task_id) WHERE released_at IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ix_worktree_reservations_active_path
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
