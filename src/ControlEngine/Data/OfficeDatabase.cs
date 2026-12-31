namespace CornerOffice.Cockpit.Engine.Data;

using CornerOffice.Cockpit.Engine.Data.Migrations;
using Microsoft.Data.Sqlite;

/// <summary>
/// Office SQLite database — separate from the Agents Observe observe.db.
/// Holds projects, employees, sessions, tasks, runs, events, approval requests,
/// decisions, commands, usage records, and schema migrations.
///
/// Schema is managed through versioned, transactional migrations (see
/// MigrationRunner and the Migration00* classes). This ensures repeatable,
/// recoverable schema upgrades from any previously committed schema version.
/// </summary>
public sealed class OfficeDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private bool _disposed;

    public OfficeDatabase(string connectionString)
    {
        _connection = new SqliteConnection(connectionString);
        _connection.Open();
        ApplyMigrationsAsync().GetAwaiter().GetResult();
    }

    public OfficeDatabase(SqliteConnection connection)
    {
        _connection = connection;
        if (_connection.State != System.Data.ConnectionState.Open)
            _connection.Open();
        ApplyMigrationsAsync().GetAwaiter().GetResult();
    }

    public SqliteConnection Connection => _connection;

    private async Task ApplyMigrationsAsync()
    {
        // Configure SQLite for reliability.
        using (var pragmaCmd = _connection.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON;";
            await pragmaCmd.ExecuteNonQueryAsync();
        }

        // Register all migrations in version order.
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
        await runner.MigrateAsync();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _connection.Dispose();
            _disposed = true;
        }
    }
}
