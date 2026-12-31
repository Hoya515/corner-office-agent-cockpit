using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;

namespace CornerOffice.Cockpit.Tests.Services;

public class TakeoverRecoveryTests
{
    [Fact]
    public async Task First_reconciliation_includes_all_uncertain_and_requeues_only_safe_interrupted()
    {
        using var db = new OfficeDatabase("Data Source=:memory:");
        using var seed = db.Connection.CreateCommand();
        seed.CommandText = """
            INSERT INTO commands (command_id,target_type,target_id,operation,expires_at,is_idempotent,status,claimed_at)
            VALUES ('historical','task','t','synthetic','2099-01-01T00:00:00Z',1,'uncertain',NULL),
                   ('interrupted','task','t','synthetic','2099-01-01T00:00:00Z',0,'acknowledged','2000-01-01T00:00:00Z'),
                   ('safe','task','t','synthetic','2099-01-01T00:00:00Z',1,'dispatched','2000-01-01T00:00:00Z');
            """;
        await seed.ExecuteNonQueryAsync();
        var queue = new CommandQueue(db);
        var recovery = new RecoveryService(db, new EventStore(db), new ApprovalStore(db), queue);
        var result = await recovery.ReconcileAfterRestartAsync();
        Assert.Equal("safe", Assert.Single(result.SafeToRetry).CommandId);
        Assert.Equal(new[] { "historical", "interrupted" }, result.NeedsOperatorReview.Select(c => c.CommandId).OrderBy(x => x).ToArray());
        Assert.All(result.NeedsOperatorReview, c => Assert.Equal(CommandStatus.Uncertain, c.Status));
        var again = await recovery.ReconcileAfterRestartAsync();
        Assert.Equal(2, again.NeedsOperatorReview.Count);
        Assert.Single(again.SafeToRetry);
    }
    [Fact]
    public async Task Migration_eight_does_not_assume_historical_success_or_change_outcome_text()
    {
        using var db = new OfficeDatabase("Data Source=:memory:");
        using var seed = db.Connection.CreateCommand();
        seed.CommandText = """
            INSERT INTO commands (command_id,target_type,target_id,operation,expires_at,is_idempotent,status,outcome)
            VALUES ('legacy-verified','task','t','synthetic','2099-01-01T00:00:00Z',1,'verified','original message'),
                   ('queued','task','t','synthetic','2099-01-01T00:00:00Z',0,'queued',NULL);
            """;
        await seed.ExecuteNonQueryAsync();

        // Exercise the repair SQL against a synthetic pre-repair status.
        using var repair = db.Connection.CreateCommand();
        repair.CommandText = new CornerOffice.Cockpit.Engine.Data.Migrations.Migration008_CorrectHistoricalOutcomes().UpSql;
        await repair.ExecuteNonQueryAsync();
        var queue = new CommandQueue(db);
        var uncertain = Assert.Single(await queue.ListStaleClaimsAsync());
        Assert.Equal("legacy-verified", uncertain.CommandId);
        Assert.Equal("original message", uncertain.Outcome);
        Assert.Null(uncertain.CompletedAt);
        Assert.Equal("queued", Assert.Single(await queue.ListPendingAsync()).CommandId);
    }
}