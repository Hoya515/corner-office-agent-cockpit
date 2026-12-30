namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Durable event store for telemetry captured from the observe layer.
/// Events are treated as untrusted; never treated as executable control instructions.
/// Persistent event cursors support deduplication and reconciliation of out-of-order events.
/// </summary>
public sealed class EventStore : IEventStore
{
    private readonly OfficeDatabase _db;

    public EventStore(OfficeDatabase db) => _db = db;

    public async Task AppendAsync(Event @event, CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO events
    (event_id, session_id, employee_id, project_id, type, payload, occurred_at, cursor)
VALUES (@id, @sessionId, @employeeId, @projectId, @type, @payload, @occurredAt, @cursor)";
        cmd.Parameters.AddWithValue("@id", @event.EventId);
        cmd.Parameters.AddWithValue("@sessionId", @event.SessionId);
        cmd.Parameters.AddWithValue("@employeeId", @event.EmployeeId);
        cmd.Parameters.AddWithValue("@projectId", @event.ProjectId);
        cmd.Parameters.AddWithValue("@type", @event.Type);
        cmd.Parameters.AddWithValue("@payload", (object?)@event.Payload ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@occurredAt", @event.OccurredAt.ToString("o"));
        cmd.Parameters.AddWithValue("@cursor", @event.Cursor);

        await cmd.ExecuteNonQueryAsync(ct);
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
}
