namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Durable event store for telemetry captured from the observe layer.
/// Events are treated as untrusted; never treated as executable control instructions.
///
/// Cursor and ordering semantics:
///   * Cursors are assigned server-side (MAX(cursor) + 1). Callers must not supply
///     their own cursor; any supplied cursor is ignored for ordering purposes.
///   * INSERT OR IGNORE deduplicates by event_id: re-inserting the same event is a
///     no-op rather than a key error.
///   * Reads use cursor > afterCursor and are ordered by cursor ASC. Because cursors
///     are assigned at insert time in monotonic order, a late event cannot be
///     "below" an already-advanced cursor for the same session — its cursor will be
///     higher than any previously read cursor for that session.
///   * Out-of-order delivery across sessions is handled by reading each session's
///     cursor independently; there is no global ordering guarantee across sessions.
/// </summary>
public sealed class EventStore : IEventStore
{
    private readonly OfficeDatabase _db;

    public EventStore(OfficeDatabase db) => _db = db;

    public async Task AppendAsync(Event @event, CancellationToken ct = default)
    {
        // Retry loop: concurrent appends may compute the same cursor for a session.
        // The UNIQUE index on (session_id, cursor) makes exactly one insert succeed;
        // the loser rolls back and recomputes from the new MAX(cursor). Cursors stay
        // unique and monotonic per session under any concurrency.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var tx = _db.Connection.BeginTransaction();
            try
            {
                await ValidateAttributionInTransactionAsync(@event, ct, tx);

                var nextCursor = await GetNextCursorInTransactionAsync(@event.SessionId, ct, tx);

                using var cmd = _db.Connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = @"
INSERT OR IGNORE INTO events
    (event_id, session_id, employee_id, project_id, type, payload, occurred_at, cursor)
VALUES (@id, @sessionId, @employeeId, @projectId, @type, @payload, @occurredAt, @cursor)";
                cmd.Parameters.AddWithValue("@id", @event.EventId);
                cmd.Parameters.AddWithValue("@sessionId", @event.SessionId);
                cmd.Parameters.AddWithValue("@employeeId", @event.EmployeeId);
                cmd.Parameters.AddWithValue("@projectId", @event.ProjectId);
                cmd.Parameters.AddWithValue("@type", @event.Type);
                cmd.Parameters.AddWithValue("@payload", (object?)@event.Payload ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@occurredAt", ToUtcString(@event.OccurredAt));
                cmd.Parameters.AddWithValue("@cursor", nextCursor);

                await cmd.ExecuteNonQueryAsync(ct);

                tx.Commit();
                return;
            }
            catch (SqliteException ex) when (IsSqliteConstraint(ex))
            {
                // Duplicate cursor from a concurrent append — recompute and retry.
                tx.Rollback();
                if (attempt == 4)
                    throw;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }
    }

    /// <summary>
    /// Returns true when the SQLite exception is a constraint violation (error code
    /// SQLITE_CONSTRAINT = 19), e.g. a duplicate (session_id, cursor) from a
    /// concurrent append.
    /// </summary>
    private static bool IsSqliteConstraint(SqliteException ex) => ex.SqliteErrorCode == 19;

    /// <summary>
    /// Confirms the session exists and that the event's employee_id and project_id
    /// match the session's authoritative records. Runs within the caller's open
    /// transaction (BEGIN IMMEDIATE) so attribution and cursor allocation are
    /// atomic. Throws ArgumentException when the session is unknown or either
    /// identity mismatches, rejecting cross-project event attribution fail-closed.
    /// </summary>
    private async Task ValidateAttributionInTransactionAsync(Event @event, CancellationToken ct, SqliteTransaction tx)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
SELECT employee_id, project_id
FROM sessions
WHERE session_id = @sessionId";
        cmd.Parameters.AddWithValue("@sessionId", @event.SessionId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            throw new ArgumentException(
                $"Unknown session_id '{@event.SessionId}': cannot attribute event to an unknown session.",
                nameof(@event.SessionId));
        }

        var sessionEmployeeId = reader.GetString(0);
        var sessionProjectId = reader.GetString(1);

        if (!string.Equals(@event.EmployeeId, sessionEmployeeId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Event employee_id '{@event.EmployeeId}' does not match session '{@event.SessionId}' owner '{sessionEmployeeId}'.",
                nameof(@event.EmployeeId));
        }

        if (!string.Equals(@event.ProjectId, sessionProjectId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Event project_id '{@event.ProjectId}' does not match session '{@event.SessionId}' project '{sessionProjectId}'.",
                nameof(@event.ProjectId));
        }
    }

    public async Task<IReadOnlyList<Event>> ReadSinceAsync(string sessionId, long afterCursor,
        CancellationToken ct = default)
    {
        var results = new List<Event>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT event_id, session_id, employee_id, project_id, type, payload, occurred_at, cursor
FROM events
WHERE session_id = @sessionId AND cursor > @afterCursor
ORDER BY cursor ASC";
        cmd.Parameters.AddWithValue("@sessionId", sessionId);
        cmd.Parameters.AddWithValue("@afterCursor", afterCursor);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(new Event
            {
                EventId = reader.GetString(0),
                SessionId = reader.GetString(1),
                EmployeeId = reader.GetString(2),
                ProjectId = reader.GetString(3),
                Type = reader.GetString(4),
                Payload = reader.IsDBNull(5) ? null : reader.GetString(5),
                OccurredAt = DateTimeOffset.Parse(reader.GetString(6)),
                Cursor = reader.GetInt64(7)
            });
        }
        return results;
    }

    public async Task<long> GetCursorAsync(string sessionId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT COALESCE(MAX(cursor), 0)
FROM events
WHERE session_id = @sessionId";
        cmd.Parameters.AddWithValue("@sessionId", sessionId);

        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    /// <summary>
    /// Returns the next cursor value for a session: MAX(cursor) + 1, or 1 if none exist.
    /// Must be called within an open write transaction (BEGIN IMMEDIATE) so the cursor
    /// allocation is atomic with the insert that consumes it.
    /// </summary>
    private async Task<long> GetNextCursorInTransactionAsync(string sessionId,
        CancellationToken ct, SqliteTransaction tx)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
SELECT COALESCE(MAX(cursor), 0) + 1
FROM events
WHERE session_id = @sessionId";
        cmd.Parameters.AddWithValue("@sessionId", sessionId);

        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    /// <summary>
    /// Normalizes a DateTimeOffset to UTC before serializing as ISO-8601 text.
    /// This guarantees correct TEXT ordering by instant regardless of the source offset.
    /// </summary>
    private static string ToUtcString(DateTimeOffset dto) =>
        dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ");
}
