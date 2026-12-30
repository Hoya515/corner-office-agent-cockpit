namespace CornerOffice.Cockpit.Engine.Data;

using Microsoft.Data.Sqlite;

/// <summary>
/// Runs versioned, transactional SQLite migrations.
///
/// Migrations are recorded in the schema_migrations table. Each migration is
/// applied within its own transaction. If a migration fails, the transaction
/// is rolled back and no partial changes persist. Migrations are repeatable:
/// already-applied versions are skipped.
/// </summary>
public sealed class MigrationRunner
{
    private readonly SqliteConnection _connection;
    private readonly IEnumerable<IMigration> _migrations;

    public MigrationRunner(SqliteConnection connection, IEnumerable<IMigration> migrations)
    {
        _connection = connection;
        _migrations = migrations.OrderBy(m => m.Version).ToList();
    }

    /// <summary>
    /// Ensures the schema_migrations table exists and applies any pending
    /// migrations in version order. Returns the result of the operation.
    /// </summary>
    public async Task<MigrationResult> MigrateAsync(CancellationToken ct = default)
    {
        await EnsureSchemaMigrationsTableAsync(ct);

        var currentVersion = await GetCurrentVersionAsync(ct);
        var applied = new List<MigrationEntry>();

        foreach (var migration in _migrations)
        {
            if (migration.Version <= currentVersion)
                continue; // already applied

            await ApplyMigrationAsync(migration, applied, ct);
            currentVersion = migration.Version;
        }

        return new MigrationResult
        {
            TargetVersion = _migrations.LastOrDefault()?.Version ?? 0,
            CurrentVersion = currentVersion,
            Applied = applied,
            WasAlreadyCurrent = applied.Count == 0 && currentVersion > 0
        };
    }

    /// <summary>
    /// Returns the current schema version (highest applied migration version,
    /// or 0 if none applied).
    /// </summary>
    public async Task<long> GetCurrentVersionAsync(CancellationToken ct = default)
    {
        await EnsureSchemaMigrationsTableAsync(ct);

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private async Task EnsureSchemaMigrationsTableAsync(CancellationToken ct)
    {
        // Use a DDL-compatible shape: `name` is added conditionally below so
        // historical schemas (created before the `name` column existed) can
        // still be opened. `CREATE TABLE IF NOT EXISTS` is a no-op when the
        // table already exists, so legacy tables are preserved.
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS schema_migrations (
    version INTEGER PRIMARY KEY,
    applied_at TEXT NOT NULL DEFAULT (datetime('now'))
)";
        await cmd.ExecuteNonQueryAsync(ct);

        // Historical schema_migrations tables lack the `name` column added in
        // this migration cycle. Add it if missing so INSERTs with `name` work.
        using var infoCmd = _connection.CreateCommand();
        infoCmd.CommandText = "PRAGMA table_info(schema_migrations)";
        using var reader = await infoCmd.ExecuteReaderAsync(ct);
        var hasName = false;
        while (await reader.ReadAsync(ct))
        {
            if (string.Equals(reader.GetString(1), "name", StringComparison.OrdinalIgnoreCase))
            {
                hasName = true;
                break;
            }
        }
        if (!hasName)
        {
            using var alterCmd = _connection.CreateCommand();
            alterCmd.CommandText = "ALTER TABLE schema_migrations ADD COLUMN name TEXT";
            await alterCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private async Task ApplyMigrationAsync(IMigration migration,
        List<MigrationEntry> applied, CancellationToken ct)
    {
        using var tx = _connection.BeginTransaction();
        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = migration.UpSql;
            await cmd.ExecuteNonQueryAsync(ct);

            using var insertCmd = _connection.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText = @"
INSERT INTO schema_migrations (version, name, applied_at)
VALUES (@version, @name, @appliedAt)";
            insertCmd.Parameters.AddWithValue("@version", migration.Version);
            insertCmd.Parameters.AddWithValue("@name", migration.Name);
            insertCmd.Parameters.AddWithValue("@appliedAt", DateTimeOffset.UtcNow.ToString("o"));
            await insertCmd.ExecuteNonQueryAsync(ct);

            tx.Commit();

            applied.Add(new MigrationEntry
            {
                Version = migration.Version,
                Name = migration.Name,
                AppliedAt = DateTimeOffset.UtcNow.ToString("o")
            });
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }
}
