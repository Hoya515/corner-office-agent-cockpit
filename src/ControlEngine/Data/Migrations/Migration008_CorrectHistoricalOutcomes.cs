namespace CornerOffice.Cockpit.Engine.Data.Migrations;

using CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// Migration 8: Correct incorrectly verified historical command outcomes.
///
/// Migration 006 (before R2-002/R2-004 correction) promoted legacy 'completed'
/// commands to 'verified' based on message-text inference. That string-based
/// inference could fabricate success. This forward migration reverts any
/// command that was incorrectly promoted to 'verified' back to 'uncertain',
/// so operator reconciliation can determine the actual external effect.
///
/// R2-002: Never promote historical command outcomes to verified based on
/// message text. Uncertain commands without claim timestamps must appear in
/// operator reconciliation (ListStaleClaimsAsync includes uncertain commands
/// regardless of claimed_at).
/// </summary>
public sealed class Migration008_CorrectHistoricalOutcomes : IMigration
{
    public long Version => 8;
    public string Name => "CorrectHistoricalOutcomes";

    public string UpSql => @"
-- R2-002: Revert any command incorrectly promoted to 'verified' by the
-- pre-R2-004 Migration006 string-based inference. 'Verified' must never be
-- fabricated from message text; it must only come from explicit caller
-- confirmation via CommandExecutionResult.Success.
UPDATE commands SET status = 'uncertain'
WHERE status = 'verified';

-- Ensure uncertain commands without claim timestamps appear in operator
-- reconciliation: ListStaleClaimsAsync includes uncertain commands regardless
-- of claimed_at (see CommandQueue.ListStaleClaimsAsync).
-- No schema change needed here; the ListStaleClaimsAsync query already
-- selects uncertain commands. This migration is the forward-commit marker
-- that historical databases must apply before trusting 'verified' status.
";

    public string? DownSql => @"
SELECT 1;
";
}
