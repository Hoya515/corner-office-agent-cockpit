namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 5: Fix worktree_reservations task_id uniqueness.
///
/// Migration 004 declared `task_id TEXT NOT NULL UNIQUE`, which prevents a
/// task from re-acquiring a worktree after its reservation is released.
/// SQLite cannot ALTER COLUMN constraints, so this migration recreates the
/// table with `task_id` non-unique and replaces the column-level UNIQUE with
/// an active-only partial unique index (task_id WHERE released_at IS NULL).
/// A task may hold at most one active reservation; released reservations are
/// historical and do not block re-acquisition.
/// </summary>
public sealed class Migration005_WorktreeReservationFix : IMigration
{
    public long Version => 5;
    public string Name => "WorktreeReservationFix";

    public string UpSql => @"
-- Recreate worktree_reservations without the overly strict task_id UNIQUE.
CREATE TABLE IF NOT EXISTS worktree_reservations_new (
    reservation_id TEXT PRIMARY KEY,
    task_id TEXT NOT NULL,
    worktree_path TEXT NOT NULL COLLATE NOCASE,
    reserved_at TEXT NOT NULL DEFAULT (datetime('now')),
    released_at TEXT
);

INSERT INTO worktree_reservations_new
SELECT reservation_id, task_id, worktree_path, reserved_at, released_at
FROM worktree_reservations;

DROP TABLE worktree_reservations;

ALTER TABLE worktree_reservations_new RENAME TO worktree_reservations;

CREATE INDEX IF NOT EXISTS ix_worktree_reservations_task
    ON worktree_reservations(task_id);

-- Active-only uniqueness: one active reservation per task and per worktree.
CREATE UNIQUE INDEX IF NOT EXISTS ix_worktree_reservations_active_task
    ON worktree_reservations(task_id) WHERE released_at IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ix_worktree_reservations_active_path
    ON worktree_reservations(worktree_path) WHERE released_at IS NULL;
";

    public string? DownSql => @"
DROP INDEX IF EXISTS ix_worktree_reservations_active_path;
DROP INDEX IF EXISTS ix_worktree_reservations_active_task;
DROP INDEX IF EXISTS ix_worktree_reservations_task;
DROP TABLE IF EXISTS worktree_reservations;
";
}
