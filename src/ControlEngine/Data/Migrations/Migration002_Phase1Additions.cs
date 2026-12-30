namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 2: Phase 1 additions.
///
/// Adds the is_archived column to projects (for soft delete/archive support)
/// and the claim_token column to commands (for claim-token fencing).
/// These columns were added during Phase 1 local foundation work.
/// </summary>
public sealed class Migration002_Phase1Additions : IMigration
{
    public long Version => 2;
    public string Name => "Phase1Additions";

    public string UpSql => @"
-- Add is_archived to projects (Phase 1: project archive support)
ALTER TABLE projects ADD COLUMN is_archived INTEGER NOT NULL DEFAULT 0;

-- Add claim_token to commands (Phase 1: claim-token fencing)
ALTER TABLE commands ADD COLUMN claim_token TEXT;
";

    public string? DownSql => @"
-- SQLite does not support DROP COLUMN in older versions; these columns
/// remain but are no longer used if rolled back.
SELECT 1;
";
}
