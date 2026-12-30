namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Durable command queue. Commands use unique IDs, expirations, and preconditions.
/// Retry only safely idempotent operations; reconcile uncertain outcomes before reissuing.
/// </summary>
public sealed class CommandQueue : ICommandQueue
{
    private readonly OfficeDatabase _db;

    public CommandQueue(OfficeDatabase db) => _db = db;

    public async Task<string> EnqueueAsync(Command command,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(command.CommandId) ? Guid.NewGuid().ToString("N") : command.CommandId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO commands
    (command_id, target_type, target_id, operation, payload, expires_at,
     preconditions, is_idempotent, created_at)
VALUES (@id, @targetType, @targetId, @operation, @payload, @expiresAt,
        @preconditions, @isIdempotent, @createdAt)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@targetType", command.TargetType);
        cmd.Parameters.AddWithValue("@targetId", command.TargetId);
        cmd.Parameters.AddWithValue("@operation", command.Operation);
        cmd.Parameters.AddWithValue("@payload", (object?)command.Payload ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@expiresAt", command.ExpiresAt.ToString("o"));
        cmd.Parameters.AddWithValue("@preconditions", (object?)command.Preconditions ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isIdempotent", command.IsIdempotent ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAt", command.CreatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    public async Task<Command?> DequeueDueAsync(CancellationToken ct = default)
    {
        // Dequeue the earliest pending command that hasn't expired.
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT command_id, target_type, target_id, operation, payload, expires_at,
       preconditions, is_idempotent, created_at
FROM commands
WHERE expires_at > @now
ORDER BY created_at ASC
LIMIT 1";
        cmd.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("o"));

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return new Command
        {
            CommandId = reader.GetString(0),
            TargetType = reader.GetString(1),
            TargetId = reader.GetString(2),
            Operation = reader.GetString(3),
            Payload = reader.IsDBNull(4) ? null : reader.GetString(4),
            ExpiresAt = DateTimeOffset.Parse(reader.GetString(5)),
            Preconditions = reader.IsDBNull(6) ? null : reader.GetString(6),
            IsIdempotent = reader.GetInt32(7) == 1,
            CreatedAt = DateTimeOffset.Parse(reader.GetString(8))
        };
    }

    public async Task CompleteAsync(string commandId, string? outcome,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
DELETE FROM commands
WHERE command_id = @id";
        cmd.Parameters.AddWithValue("@id", commandId);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<Command>> ListPendingAsync(CancellationToken ct = default)
    {
        var results = new List<Command>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT command_id, target_type, target_id, operation, payload, expires_at,
       preconditions, is_idempotent, created_at
FROM commands
WHERE expires_at > @now
ORDER BY created_at ASC";
        cmd.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("o"));

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(new Command
            {
                CommandId = reader.GetString(0),
                TargetType = reader.GetString(1),
                TargetId = reader.GetString(2),
                Operation = reader.GetString(3),
                Payload = reader.IsDBNull(4) ? null : reader.GetString(4),
                ExpiresAt = DateTimeOffset.Parse(reader.GetString(5)),
                Preconditions = reader.IsDBNull(6) ? null : reader.GetString(6),
                IsIdempotent = reader.GetInt32(7) == 1,
                CreatedAt = DateTimeOffset.Parse(reader.GetString(8))
            });
        }
        return results;
    }
}
