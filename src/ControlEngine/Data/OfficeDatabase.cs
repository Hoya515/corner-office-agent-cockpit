namespace CornerOffice.Cockpit.Engine.Data;

using Microsoft.Data.Sqlite;

/// <summary>
/// Office SQLite database — separate from the Agents Observe observe.db.
/// Holds projects, employees, sessions, tasks, runs, events, approval requests,
/// decisions, commands, usage records, and schema migrations.
/// </summary>
public sealed class OfficeDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private bool _disposed;

    public OfficeDatabase(string connectionString)
    {
        _connection = new SqliteConnection(connectionString);
        _connection.Open();
        EnsureSchemaAsync().GetAwaiter().GetResult();
    }

    public OfficeDatabase(SqliteConnection connection)
    {
        _connection = connection;
        if (_connection.State != System.Data.ConnectionState.Open)
            _connection.Open();
        EnsureSchemaAsync().GetAwaiter().GetResult();
    }

    public SqliteConnection Connection => _connection;

    private async Task EnsureSchemaAsync()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = @"
PRAGMA journal_mode = WAL;
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS schema_migrations (
    version INTEGER PRIMARY KEY,
    applied_at TEXT NOT NULL DEFAULT (datetime('now'))
);

CREATE TABLE IF NOT EXISTS projects (
    project_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    description TEXT,
    canonical_repository TEXT,
    working_root TEXT,
    roadmap TEXT,
    policies TEXT,
    budget REAL,
    is_archived INTEGER NOT NULL DEFAULT 0,
    created_at TEXT NOT NULL DEFAULT (datetime('now'))
);

CREATE TABLE IF NOT EXISTS employees (
    employee_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    title TEXT,
    role TEXT NOT NULL,
    avatar_hint TEXT,
    hired_on TEXT NOT NULL DEFAULT (datetime('now')),
    is_archived INTEGER NOT NULL DEFAULT 0,
    created_at TEXT NOT NULL DEFAULT (datetime('now'))
);

CREATE TABLE IF NOT EXISTS providers (
    provider_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    version TEXT NOT NULL,
    capabilities INTEGER NOT NULL DEFAULT 0,
    healthy INTEGER NOT NULL DEFAULT 0,
    last_seen TEXT NOT NULL DEFAULT (datetime('now')),
    health_note TEXT
);

CREATE TABLE IF NOT EXISTS sessions (
    session_id TEXT PRIMARY KEY,
    employee_id TEXT NOT NULL,
    project_id TEXT NOT NULL,
    started_at TEXT NOT NULL DEFAULT (datetime('now')),
    ended_at TEXT,
    current_task TEXT,
    status_light INTEGER NOT NULL DEFAULT 4,
    FOREIGN KEY (employee_id) REFERENCES employees(employee_id),
    FOREIGN KEY (project_id) REFERENCES projects(project_id)
);

CREATE TABLE IF NOT EXISTS tasks (
    task_id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL,
    assigned_employee_id TEXT,
    dependencies TEXT,
    goal TEXT,
    scope TEXT,
    acceptance_criteria TEXT,
    risk TEXT,
    required_owner_decisions TEXT,
    branch TEXT,
    worktree TEXT,
    created_at TEXT NOT NULL DEFAULT (datetime('now')),
    FOREIGN KEY (project_id) REFERENCES projects(project_id),
    FOREIGN KEY (assigned_employee_id) REFERENCES employees(employee_id)
);

CREATE TABLE IF NOT EXISTS runs (
    run_id TEXT PRIMARY KEY,
    task_id TEXT NOT NULL,
    session_id TEXT NOT NULL,
    head_sha TEXT,
    branch TEXT,
    worktree TEXT,
    started_at TEXT NOT NULL DEFAULT (datetime('now')),
    ended_at TEXT,
    status_light INTEGER NOT NULL DEFAULT 4,
    FOREIGN KEY (task_id) REFERENCES tasks(task_id),
    FOREIGN KEY (session_id) REFERENCES sessions(session_id)
);

CREATE TABLE IF NOT EXISTS events (
    event_id TEXT PRIMARY KEY,
    session_id TEXT NOT NULL,
    employee_id TEXT NOT NULL,
    project_id TEXT NOT NULL,
    type TEXT NOT NULL,
    payload TEXT,
    occurred_at TEXT NOT NULL DEFAULT (datetime('now')),
    cursor INTEGER NOT NULL,
    FOREIGN KEY (session_id) REFERENCES sessions(session_id),
    FOREIGN KEY (employee_id) REFERENCES employees(employee_id),
    FOREIGN KEY (project_id) REFERENCES projects(project_id)
);

CREATE INDEX IF NOT EXISTS ix_events_session_cursor ON events(session_id, cursor);
CREATE INDEX IF NOT EXISTS ix_events_type ON events(type);

CREATE TABLE IF NOT EXISTS approval_requests (
    approval_id TEXT PRIMARY KEY,
    target_type TEXT NOT NULL,
    target_id TEXT NOT NULL,
    target_revision_fingerprint TEXT NOT NULL DEFAULT '',
    requested_by TEXT NOT NULL,
    description TEXT,
    risk_evidence TEXT,
    requested_at TEXT NOT NULL DEFAULT (datetime('now'))
);

CREATE TABLE IF NOT EXISTS decisions (
    decision_id TEXT PRIMARY KEY,
    approval_id TEXT NOT NULL UNIQUE,
    actor TEXT NOT NULL,
    outcome INTEGER NOT NULL,
    comment TEXT,
    decided_at TEXT NOT NULL DEFAULT (datetime('now')),
    dispatch_status TEXT,
    verified_outcome TEXT,
    FOREIGN KEY (approval_id) REFERENCES approval_requests(approval_id)
);

CREATE TABLE IF NOT EXISTS commands (
    command_id TEXT PRIMARY KEY,
    target_type TEXT NOT NULL,
    target_id TEXT NOT NULL,
    operation TEXT NOT NULL,
    payload TEXT,
    expires_at TEXT NOT NULL,
    preconditions TEXT,
    is_idempotent INTEGER NOT NULL DEFAULT 0,
    status TEXT NOT NULL DEFAULT 'pending', -- pending | claimed | completed | failed
    claimed_by TEXT,
    claimed_at TEXT,
    claim_token TEXT,
    completed_at TEXT,
    outcome TEXT,
    created_at TEXT NOT NULL DEFAULT (datetime('now'))
);

CREATE TABLE IF NOT EXISTS usage_records (
    usage_id TEXT PRIMARY KEY,
    employee_id TEXT NOT NULL,
    project_id TEXT NOT NULL,
    type TEXT NOT NULL,
    quantity REAL NOT NULL DEFAULT 0,
    recorded_at TEXT NOT NULL DEFAULT (datetime('now')),
    FOREIGN KEY (employee_id) REFERENCES employees(employee_id),
    FOREIGN KEY (project_id) REFERENCES projects(project_id)
);
";
        await cmd.ExecuteNonQueryAsync();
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
