namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 6: Command state column migration and legacy status preservation.
///
/// Adds missing command state columns to historical schemas that predate
/// P0-QA-005 (typed command completion states). Columns are added
/// idempotently — ALTER TABLE ADD COLUMN is skipped if the column already
/// exists (handled by MigrationRunner's duplicate-column tolerance).
///
/// R2-002: Never promote historical command outcomes to verified based on
/// message text. Legacy 'completed' status is preserved as 'uncertain' so
/// that operator reconciliation can determine the actual external effect.
/// String-based outcome inference is never used to fabricate success.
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

-- R2-002: Legacy 'completed' status is preserved as 'uncertain' — never
-- promoted to 'verified' based on message text. Operator reconciliation
-- must determine whether the external effect was actually applied.
UPDATE commands SET status = 'uncertain', completed_at = COALESCE(completed_at, datetime('now'))
WHERE status = 'completed';

-- Ensure all remaining null/empty statuses default to 'queued' (fail closed).
UPDATE commands SET status = 'queued' WHERE status IS NULL OR status = '';
";

    public string? DownSql => @"
-- SQLite does not support DROP COLUMN; legacy columns remain but are unused.
SELECT 1;
";
}
