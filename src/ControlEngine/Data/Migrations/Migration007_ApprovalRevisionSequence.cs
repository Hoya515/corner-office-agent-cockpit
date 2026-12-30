namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 7: Approval revision sequence for authoritative state.
///
/// Adds a `revision_sequence` column to target_revisions so that authoritative
/// revision state can be established independently of approval request
/// timestamps. When two approval requests for the same target have identical
/// timestamps, the conflict is rejected (first write wins) rather than
/// silently overwriting — the revision_sequence tracks write order without
/// relying on timestamps for authority.
///
/// R2-003: Conflicting approval revisions with identical timestamps are
/// rejected; authoritative revision state is independent of request timestamps.
/// </summary>
public sealed class Migration007_ApprovalRevisionSequence : IMigration
{
    public long Version => 7;
    public string Name => "ApprovalRevisionSequence";

    public string UpSql => @"
-- Add revision_sequence for authoritative revision tracking independent of timestamps.
ALTER TABLE target_revisions ADD COLUMN revision_sequence INTEGER NOT NULL DEFAULT 0;

-- Backfill existing rows with a sequence based on rowid order (write order).
UPDATE target_revisions SET revision_sequence = rowid WHERE revision_sequence = 0;
";

    public string? DownSql => @"
SELECT 1;
";
}
