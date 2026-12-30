using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Data.Migrations;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class MigrationTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public MigrationTests()
    {
        // In-memory SQLite database for migration testing.
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    [Fact]
    public async Task Migration1_creates_all_base_tables()
    {
        var migrations = new List<IMigration> { new Migration001_InitialSchema() };
        var runner = new MigrationRunner(_connection, migrations);

        var result = await runner.MigrateAsync();

        Assert.Single(result.Applied);
        Assert.Equal(1, result.Applied[0].Version);
        Assert.Equal("InitialSchema", result.Applied[0].Name);
        Assert.Equal(1, result.CurrentVersion);
        Assert.False(result.WasAlreadyCurrent);

        // Verify all expected tables exist.
        var tables = await GetTableNamesAsync();
        Assert.Contains("projects", tables);
        Assert.Contains("employees", tables);
        Assert.Contains("providers", tables);
        Assert.Contains("sessions", tables);
        Assert.Contains("tasks", tables);
        Assert.Contains("runs", tables);
        Assert.Contains("events", tables);
        Assert.Contains("approval_requests", tables);
        Assert.Contains("decisions", tables);
        Assert.Contains("commands", tables);
        Assert.Contains("usage_records", tables);
        Assert.Contains("schema_migrations", tables);
    }

    [Fact]
    public async Task Migration2_adds_phase1_columns()
    {
        // Apply Migration 1 first.
        var v1 = new List<IMigration> { new Migration001_InitialSchema() };
        var runner1 = new MigrationRunner(_connection, v1);
        await runner1.MigrateAsync();

        // Verify claim_token does NOT exist yet (Migration 1 schema).
        var columnsBefore = await GetColumnNamesAsync("commands");
        Assert.DoesNotContain("claim_token", columnsBefore);
        Assert.DoesNotContain("is_archived", await GetColumnNamesAsync("projects"));

        // Apply Migration 2.
        var v2 = new List<IMigration> { new Migration002_Phase1Additions() };
        var runner2 = new MigrationRunner(_connection, v2);
        var result = await runner2.MigrateAsync();

        Assert.Single(result.Applied);
        Assert.Equal(2, result.Applied[0].Version);
        Assert.Equal("Phase1Additions", result.Applied[0].Name);
        Assert.Equal(2, result.CurrentVersion);

        // Verify new columns exist.
        Assert.Contains("claim_token", await GetColumnNamesAsync("commands"));
        Assert.Contains("is_archived", await GetColumnNamesAsync("projects"));
    }

    [Fact]
    public async Task Migrations_are_repeatable_applying_twice_is_no_op()
    {
        var migrations = new List<IMigration>
        {
            new Migration001_InitialSchema(),
            new Migration002_Phase1Additions(),
        };
        var runner = new MigrationRunner(_connection, migrations);

        var first = await runner.MigrateAsync();
        Assert.Equal(2, first.Applied.Count);
        Assert.Equal(2, first.CurrentVersion);
        Assert.False(first.WasAlreadyCurrent);

        var second = await runner.MigrateAsync();
        Assert.Empty(second.Applied);
        Assert.Equal(2, second.CurrentVersion);
        Assert.True(second.WasAlreadyCurrent);
    }

    [Fact]
    public async Task Migration_upgrade_preserves_existing_data()
    {
        // Apply Migration 1 (historical schema).
        var v1 = new List<IMigration> { new Migration001_InitialSchema() };
        var runner1 = new MigrationRunner(_connection, v1);
        await runner1.MigrateAsync();

        // Insert data under Migration 1 schema.
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO projects (project_id, name, description)
VALUES ('proj-1', 'Test Project', 'A test project');
INSERT INTO employees (employee_id, name, role, hired_on)
VALUES ('emp-1', 'Test Employee', 0, '2026-01-01T00:00:00Z');
INSERT INTO commands (command_id, target_type, target_id, operation, expires_at, is_idempotent)
VALUES ('cmd-1', 'task', 'task-1', 'start', '2026-12-31T23:59:59Z', 1);
";
        await cmd.ExecuteNonQueryAsync();

        // Apply Migration 2 (upgrade).
        var v2 = new List<IMigration> { new Migration002_Phase1Additions() };
        var runner2 = new MigrationRunner(_connection, v2);
        await runner2.MigrateAsync();

        // Verify data is preserved.
        using var verifyCmd = _connection.CreateCommand();
        verifyCmd.CommandText = "SELECT name FROM projects WHERE project_id = 'proj-1'";
        var projectName = (string?)await verifyCmd.ExecuteScalarAsync();
        Assert.Equal("Test Project", projectName);

        verifyCmd.CommandText = "SELECT name FROM employees WHERE employee_id = 'emp-1'";
        var employeeName = (string?)await verifyCmd.ExecuteScalarAsync();
        Assert.Equal("Test Employee", employeeName);

        verifyCmd.CommandText = "SELECT operation FROM commands WHERE command_id = 'cmd-1'";
        var operation = (string?)await verifyCmd.ExecuteScalarAsync();
        Assert.Equal("start", operation);

        // Verify new columns have default values.
        verifyCmd.CommandText = "SELECT is_archived FROM projects WHERE project_id = 'proj-1'";
        var isArchived = Convert.ToInt32(await verifyCmd.ExecuteScalarAsync());
        Assert.Equal(0, isArchived);

        verifyCmd.CommandText = "SELECT claim_token FROM commands WHERE command_id = 'cmd-1'";
        var claimToken = await verifyCmd.ExecuteScalarAsync();
        Assert.Equal(DBNull.Value, claimToken);
    }

    [Fact]
    public async Task GetCurrentVersion_returns_zero_for_fresh_database()
    {
        var runner = new MigrationRunner(_connection, new List<IMigration>
        {
            new Migration001_InitialSchema(),
        });

        var version = await runner.GetCurrentVersionAsync();
        Assert.Equal(0, version);
    }

    [Fact]
    public async Task GetCurrentVersion_returns_applied_version()
    {
        var migrations = new List<IMigration> { new Migration001_InitialSchema() };
        var runner = new MigrationRunner(_connection, migrations);
        await runner.MigrateAsync();

        var version = await runner.GetCurrentVersionAsync();
        Assert.Equal(1, version);
    }

    private async Task<IReadOnlyList<string>> GetTableNamesAsync()
    {
        var tables = new List<string>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }
        return tables;
    }

    private async Task<IReadOnlyList<string>> GetColumnNamesAsync(string tableName)
    {
        var columns = new List<string>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tableName})";
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(1));
        }
        return columns;
    }

    [Fact]
    public async Task Historical_schema_without_name_column_can_reopen()
    {
        // Simulate a historical database where Migration 001 was already applied
        // (all Migration 001 tables exist) but schema_migrations lacks the `name`
        // column added in this migration cycle.
        using var v1Cmd = _connection.CreateCommand();
        v1Cmd.CommandText = new Migration001_InitialSchema().UpSql;
        await v1Cmd.ExecuteNonQueryAsync();

        // Historical schema_migrations table without the `name` column.
        using var histCmd = _connection.CreateCommand();
        histCmd.CommandText = @"
CREATE TABLE schema_migrations (
    version INTEGER PRIMARY KEY,
    applied_at TEXT NOT NULL DEFAULT (datetime('now'))
);
INSERT INTO schema_migrations (version, applied_at)
VALUES (1, '2026-01-01T00:00:00Z');";
        await histCmd.ExecuteNonQueryAsync();

        // The `name` column must be missing before migration.
        var columns = await GetColumnNamesAsync("schema_migrations");
        Assert.DoesNotContain("name", columns);

        // MigrationRunner must add the `name` column and apply pending migrations.
        var migrations = new List<IMigration>
        {
            new Migration001_InitialSchema(),
            new Migration002_Phase1Additions(),
            new Migration003_TargetRevisions(),
            new Migration004_WorktreeReservations(),
            new Migration005_WorktreeReservationFix(),
        };
        var runner = new MigrationRunner(_connection, migrations);

        var result = await runner.MigrateAsync();

        // Migration 1 was already applied (version 1 in the historical table).
        // Migrations 2-5 should be applied.
        Assert.Equal(4, result.Applied.Count);
        Assert.Equal(5, result.CurrentVersion);

        // The `name` column must now exist.
        var columnsAfter = await GetColumnNamesAsync("schema_migrations");
        Assert.Contains("name", columnsAfter);
    }

    private static IMigration Migration001_InitialSchema() =>
        new Migration001_InitialSchema();
}
