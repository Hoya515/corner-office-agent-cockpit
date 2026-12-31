using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Data.Migrations;
using Microsoft.Data.Sqlite;

namespace CornerOffice.Cockpit.Tests.Services;

/// <summary>
/// Creates an in-memory OfficeDatabase for tests using the actual migration
/// pipeline, so tests exercise the real migration code path rather than
/// duplicating schema DDL.
/// </summary>
public sealed class DatabaseTestFixture : IDisposable
{
    private readonly SqliteConnection _connection;

    public DatabaseTestFixture()
    {
        // In-memory SQLite database shared across the test.
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        // Run the actual migration pipeline so tests use the real migration code.
        var migrations = new List<IMigration>
        {
            new Migration001_InitialSchema(),
            new Migration002_Phase1Additions(),
            new Migration003_TargetRevisions(),
            new Migration004_WorktreeReservations(),
            new Migration005_WorktreeReservationFix(),
            new Migration006_CommandStateMigration(),
            new Migration007_ApprovalRevisionSequence(),
            new Migration008_CorrectHistoricalOutcomes(),
            new Migration009_TrustedRevisionAuthority(),
        };
        var runner = new MigrationRunner(_connection, migrations);
        runner.MigrateAsync().GetAwaiter().GetResult();

        SeedParentRecords();
    }

    public OfficeDatabase CreateDatabase() => new OfficeDatabase(_connection);

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    private void SeedParentRecords()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
INSERT OR IGNORE INTO projects (project_id, name) VALUES ('project-1', 'Project 1');
INSERT OR IGNORE INTO employees (employee_id, name, role) VALUES ('employee-1', 'Employee 1', 0);
INSERT OR IGNORE INTO sessions (session_id, employee_id, project_id)
VALUES ('session-1', 'employee-1', 'project-1');
";
        cmd.ExecuteNonQuery();
    }
}
