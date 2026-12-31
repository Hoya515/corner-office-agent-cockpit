namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;
using Microsoft.Data.Sqlite;

/// <summary>
/// Migration 7: Approval revision sequence for authoritative state.
///
/// Migration 7: Approval revision sequence for authoritative state.
///
/// Adds a `revision_sequence` column to target_revisions so that authoritative
/// revision state can be established independently of timestamps.
///
/// Migration 003: Conflicting approval revisions with identical timestamps are rejected.
/// R2-003: Authority is established by revision_sequence (write order), not by timestamps.
/// </summary>
public sealed class Migration007_ApprovalRevisionSequence : IMigration
{
    public long Version => 7;
    public string Name => "ApprovalRevisionSequence";

    public string UpSql => @"
-- Add revision_sequence column for authoritative revision tracking.
ALTER TABLE target_revisions ADD COLUMN revision_sequence INTEGER NOT NULL DEFAULT 0;

-- Backfill existing rows with a sequence based on rowid order (write order).
UPDATE target_revisions SET revision_sequence = rowid WHERE revision_sequence = 0;
";
    public string? DownSql => @"
SELECT 1;
";
}