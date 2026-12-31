namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 9: Trusted revision authority independent of caller timestamps.
///
/// R2-003: Establish trusted revision authority independently of caller-provided
/// timestamps. Conflicting revision evidence must invalidate approval authority
/// until reconciled.
///
/// Adds an `authority_state` column to target_revisions:
///   * 'confirmed' - single trusted fingerprint, authority established
///   * 'uncertain' - conflicting revision evidence detected, authority invalid
///     until operator reconciliation
///
/// Authority is determined by revision_sequence (server-assigned write order),
/// not by caller-provided timestamps which can be forged or backdated.
/// When a new fingerprint conflicts with an existing one, authority_state is
/// set to 'uncertain' and IsStaleAsync fails closed for all approvals on that
/// target until reconciled.
/// </summary>
public sealed class Migration009_TrustedRevisionAuthority : IMigration
{
    public long Version => 9;
    public string Name => "TrustedRevisionAuthority";

    public string UpSql => @"
-- Add authority_state column for trusted revision authority tracking.
ALTER TABLE target_revisions ADD COLUMN authority_state TEXT NOT NULL DEFAULT 'confirmed';

-- Historical conflicting requests cannot establish trusted revision authority.
UPDATE target_revisions SET authority_state = 'uncertain'
WHERE EXISTS (
    SELECT 1 FROM approval_requests a
    WHERE a.target_type = target_revisions.target_type
      AND a.target_id = target_revisions.target_id
      AND a.target_revision_fingerprint <> target_revisions.current_revision_fingerprint
);
-- Existing rows with no conflicting fingerprint retain the original local baseline.
-- New submissions with conflicting fingerprints will set authority_state = 'uncertain'.
";

    public string? DownSql => @"
SELECT 1;
";
}
