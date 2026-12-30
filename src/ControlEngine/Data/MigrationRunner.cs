namespace CornerOffice.Cockpit.Engine.Data;

using Microsoft.Data.Sqlite;
using System.Text;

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
            // Execute each statement individually so that idempotent DDL
            // (e.g. ALTER TABLE ADD COLUMN on an existing column) can be
            // retried or skipped without rolling back the whole migration.
            foreach (var statement in SplitSqlStatements(migration.UpSql))
            {
                if (string.IsNullOrWhiteSpace(statement))
                    continue;

                using var cmd = _connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = statement;
                try
                {
                    await cmd.ExecuteNonQueryAsync(ct);
                }
                catch (SqliteException ex) when (IsDuplicateColumnOrIndex(ex))
                {
                    // Idempotent DDL: column or index already exists — skip.
                    continue;
                }
            }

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

    /// <summary>
    /// Splits a SQL script into individual statements on semicolons that are
    /// not inside string literals or SQL comments (-- to end of line).
    /// Suitable for simple DDL scripts.
    /// </summary>
    private static IEnumerable<string> SplitSqlStatements(string sql)
    {
        var statements = new List<string>();
        var current = new StringBuilder();
        bool inString = false;
        char stringDelimiter = '\0';
        bool inLineComment = false;

        for (int i = 0; i < sql.Length; i++)
        {
            char c = sql[i];

            if (inLineComment)
            {
                current.Append(c);
                if (c == '\n' || c == '\r')
                    inLineComment = false;
                continue;
            }

            if (inString)
            {
                current.Append(c);
                if (c == stringDelimiter)
                {
                    // Check for escaped delimiter
                    if (i + 1 < sql.Length && sql[i + 1] == stringDelimiter)
                    {
                        current.Append(sql[++i]);
                    }
                    else
                    {
                        inString = false;
                    }
                }
                continue;
            }

            // Detect start of a SQL line comment (--).
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                inLineComment = true;
                current.Append(c);
                current.Append(sql[++i]);
                continue;
            }

            if (c == '\'' || c == '"')
            {
                inString = true;
                stringDelimiter = c;
                current.Append(c);
                continue;
            }

            if (c == ';')
            {
                statements.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        var remainder = current.ToString().Trim();
        if (remainder.Length > 0)
            statements.Add(remainder);

        return statements;
    }

    /// <summary>
    /// Returns true when the SQLite exception is a duplicate column or index
    /// error, indicating idempotent DDL that can be skipped.
    /// </summary>
    private static bool IsDuplicateColumnOrIndex(SqliteException ex)
    {
        var msg = (ex.Message ?? string.Empty).ToLowerInvariant();
        return msg.Contains("duplicate column")
            || msg.Contains("duplicate index")
            || msg.Contains("already exists");
    }
}
