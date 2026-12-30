namespace CornerOffice.Cockpit.Engine.Data;

/// <summary>
/// A single database migration. Each migration has a monotonically increasing
/// version number and a name. The Up SQL is applied when upgrading; Down SQL
/// (when provided) is applied when rolling back.
///
/// Migrations are applied in version order within a single transaction. The
/// schema_migrations table records which versions have been applied, making
/// migrations repeatable and idempotent.
/// </summary>
public interface IMigration
{
    long Version { get; }
    string Name { get; }
    string UpSql { get; }
    string? DownSql { get; }
}

/// <summary>
/// Result of applying migrations.
/// </summary>
public sealed class MigrationResult
{
    public long TargetVersion { get; init; }
    public long CurrentVersion { get; init; }
    public IReadOnlyList<MigrationEntry> Applied { get; init; } = Array.Empty<MigrationEntry>();
    public bool WasAlreadyCurrent { get; init; }
}

/// <summary>
/// Record of a single applied migration.
/// </summary>
public sealed class MigrationEntry
{
    public long Version { get; init; }
    public string Name { get; init; } = string.Empty;
    public string AppliedAt { get; init; } = string.Empty;
}
