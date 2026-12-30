namespace CornerOffice.Cockpit.Shared.Contracts;

/// <summary>
/// A provider adapter (Agents Observe telemetry, provider-native control, GitHub).
/// Adapters must expose observed capabilities and version, identity, health, available
/// operations, and safe failure semantics. Unsupported capabilities stay disabled with
/// an explanation; native provider permission restrictions are always authoritative.
/// </summary>
public interface IProviderAdapter
{
    string ProviderName { get; }
    string Version { get; }
    ProviderCapability Capabilities { get; }
    bool Healthy { get; }
    string? HealthNote { get; }

    /// <summary>Validate start/resume, observe, gate, cancel, message, acknowledgement.</summary>
    Task<ProviderHealth> ProbeHealthAsync(CancellationToken ct = default);

    /// <summary>List available operations and whether each is supported.</summary>
    Task<IReadOnlyList<ProviderOperation>> ListOperationsAsync(CancellationToken ct = default);

    /// <summary>Read telemetry via supported REST/WebSocket contracts (read-only).</summary>
    Task<IReadOnlyList<EventDto>> ReadEventsAsync(string sessionId, long afterCursor, CancellationToken ct = default);
}

public sealed class ProviderHealth
{
    public bool Healthy { get; init; }
    public string? Note { get; init; }
    public ProviderCapability Capabilities { get; init; }
    public DateTimeOffset ProbedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class ProviderOperation
{
    public string Name { get; init; } = string.Empty;
    public bool Supported { get; init; }
    public string? UnsupportedReason { get; init; }
}

public sealed class EventDto
{
    public string EventId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string? Payload { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public long Cursor { get; init; }
}
