namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 3: Authoritative target revision tracking.
///
/// Creates the target_revisions table which stores the authoritative current
/// revision fingerprint for each target (target_type + target_id). This
/// replaces the previous approach of inferring the current revision from
/// approval ID ordering, which was ambiguous and unreliable.
///
/// P0-QA-003: Maintains authoritative target revision state so that
/// IsStaleAsync can correctly determine whether an approval's fingerprint
/// matches the current revision, without relying on alphabetical ID ordering.
/// </summary>
public sealed class Migration003_TargetRevisions : IMigration
{
    public long Version => 3;
    public string Name => "TargetRevisions";

    public string UpSql => @"
CREATE TABLE IF NOT EXISTS target_revisions (
    target_type TEXT NOT NULL,
    target_id TEXT NOT NULL,
    current_revision_fingerprint TEXT NOT NULL DEFAULT '',
    updated_at TEXT NOT NULL DEFAULT (datetime('now')),
    PRIMARY KEY (target_type, target_id)
);
";

    public string? DownSql => @"
DROP TABLE IF EXISTS target_revisions;
";
}
