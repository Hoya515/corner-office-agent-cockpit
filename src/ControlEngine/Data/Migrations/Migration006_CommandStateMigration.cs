namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 6: Command state column migration and legacy status normalization.
///
/// Adds missing command state columns to historical schemas that predate
/// P0-QA-005 (typed command completion states). Columns are added
/// idempotently — ALTER TABLE ADD COLUMN is skipped if the column already
/// exists (handled by MigrationRunner's duplicate-column tolerance).
///
/// Also migrates legacy command status values:
///   * 'pending'  -> 'queued'   (new initial state)
///   * 'completed' -> 'verified' or 'failed' based on the outcome column
///     (legacy 'completed' without a clear outcome is treated as 'failed' to
///     avoid fabricating success — R2-004).
///
/// Pending operations are preserved: no command rows are deleted or lost.
/// </summary>
public sealed class Migration006_CommandStateMigration : IMigration
{
    public long Version => 6;
    public string Name => "CommandStateMigration";

    public string UpSql => @"
-- Add missing command state columns (idempotent: duplicate column is skipped).
ALTER TABLE commands ADD COLUMN status TEXT NOT NULL DEFAULT 'queued';
ALTER TABLE commands ADD COLUMN claimed_by TEXT;
ALTER TABLE commands ADD COLUMN claimed_at TEXT;
ALTER TABLE commands ADD COLUMN claim_token TEXT;
ALTER TABLE commands ADD COLUMN completed_at TEXT;
ALTER TABLE commands ADD COLUMN outcome TEXT;

-- Migrate legacy command status values.
-- 'pending' (pre-P0-QA-005) becomes 'queued'.
UPDATE commands SET status = 'queued' WHERE status = 'pending';

-- Legacy 'completed' status: do not fabricate success. If the outcome column
-- indicates success, mark as 'verified'; otherwise mark as 'failed'.
UPDATE commands SET status = 'verified', completed_at = COALESCE(completed_at, datetime('now'))
WHERE status = 'completed' AND (outcome IS NOT NULL AND outcome != '' AND outcome NOT LIKE '%fail%' AND outcome NOT LIKE '%error%');

UPDATE commands SET status = 'failed', completed_at = COALESCE(completed_at, datetime('now'))
WHERE status = 'completed' AND (outcome IS NULL OR outcome = '' OR outcome LIKE '%fail%' OR outcome LIKE '%error%');

-- Ensure all remaining null/empty statuses default to 'queued' (fail closed).
UPDATE commands SET status = 'queued' WHERE status IS NULL OR status = '';
";

    public string? DownSql => @"
-- SQLite does not support DROP COLUMN; legacy columns remain but are unused.
SELECT 1;
";
}
