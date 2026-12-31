namespace CornerOffice.Cockpit.Adapters.Observe;

using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Agents Observe telemetry adapter (read-only). Observation is explicitly not control;
/// this adapter reads telemetry via supported REST/WebSocket contracts and never writes
/// directly to upstream observe.db. The upstream version/commit is pinned.
///
/// Capabilities are advertised only when the adapter is actually configured with an
/// observe.db path or API base URL. When unconfigured, no telemetry capabilities are
/// advertised and read-events is unsupported with an explanation — the adapter never
/// reports success or an empty feed as if it were functional.
/// </summary>
public sealed class ObserveAdapter : IProviderAdapter
{
    public string ProviderName => "Agents Observe";
    public string Version => PinnedVersion; // set during Phase 0 validation

    private const string PinnedVersion = "unpinned";
    private readonly string? _observeDbPath;
    private readonly string? _apiBaseUrl;

    public ObserveAdapter(string? observeDbPath = null, string? apiBaseUrl = null)
    {
        _observeDbPath = observeDbPath;
        _apiBaseUrl = apiBaseUrl;
    }

    public ProviderCapability Capabilities =>
        IsConfigured && IsReadEventsImplemented ? ProviderCapability.Observe : ProviderCapability.None;

    /// <summary>
    /// read_events is not yet implemented against a real observe.db or API.
    /// Until it is, the adapter cannot actually observe telemetry, so Capabilities
    /// stays None even when configured. This keeps capability flags, operation
    /// availability, health, and event-reading results consistent (R2-006).
    /// </summary>
    private static bool IsReadEventsImplemented => false;

    public bool Healthy => _healthy;
    public string? HealthNote => _healthNote;

    private bool _healthy;
    private string? _healthNote;

    private bool IsConfigured =>
        !string.IsNullOrEmpty(_observeDbPath) || !string.IsNullOrEmpty(_apiBaseUrl);

    public async Task<ProviderHealth> ProbeHealthAsync(CancellationToken ct = default)
    {
        bool healthy;
        string note;

        if (!IsConfigured)
        {
            healthy = false;
            note = "Agents Observe adapter is not configured: no observe.db path or API base URL provided; telemetry unavailable.";
        }
        else if (!string.IsNullOrEmpty(_apiBaseUrl))
        {
            (healthy, note) = await ProbeApiAsync(ct);
        }
        else
        {
            (healthy, note) = ProbeDbPath(_observeDbPath!);
        }

        _healthy = healthy;
        _healthNote = note;
        return new ProviderHealth { Healthy = healthy, Note = note, Capabilities = Capabilities, ProbedAt = DateTimeOffset.UtcNow };
    }

    public Task<IReadOnlyList<ProviderOperation>> ListOperationsAsync(CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            // Not configured: no operations available.
            var ops = new List<ProviderOperation>
            {
                new() { Name = "read_events", Supported = false, UnsupportedReason = "Agents Observe not configured; provide observe.db path or API base URL" },
                new() { Name = "start_resume", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
                new() { Name = "gate", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
                new() { Name = "cancel", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
                new() { Name = "message", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
                new() { Name = "acknowledge", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            };
            return Task.FromResult<IReadOnlyList<ProviderOperation>>(ops);
        }

        // Configured: read_events is NOT yet implemented against a real
        // observe.db or API. Advertising it as supported would be dishonest
        // capability reporting — the adapter returns an empty feed which
        // callers might mistake for real telemetry.
        var configuredOps = new List<ProviderOperation>
        {
            new() { Name = "read_events", Supported = false,
                UnsupportedReason = "Observe adapter configured but read_events not yet implemented against a real observe.db or API; empty feed is not meaningful telemetry" },
            new() { Name = "start_resume", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "gate", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "cancel", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "message", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "acknowledge", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
        };
        return Task.FromResult<IReadOnlyList<ProviderOperation>>(configuredOps);
    }

    public Task<IReadOnlyList<EventDto>> ReadEventsAsync(string sessionId, long afterCursor,
        CancellationToken ct = default)
    {
        // R2-006: Return an explicit unsupported result when event retrieval is
        // unimplemented, rather than a successful empty collection that could be
        // mistaken for real (empty) telemetry. read_events is not yet implemented
        // against a real observe.db or API.
        throw new NotSupportedException(
            "read_events is not implemented against a real observe.db or API. " +
            "Check Capabilities and HealthNote before calling ReadEventsAsync.");
    }

    private static (bool healthy, string note) ProbeDbPath(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path))
                return (false, $"Observe database not found at {path}");
            // File existence is only a first check; Phase 0 must validate the schema
            // and read access before advertising observe as healthy.
            return (false, $"Observe database file exists at {path} but schema/read access not yet validated (Phase 0 pending).");
        }
        catch (Exception ex)
        {
            return (false, $"Unable to probe observe database: {ex.Message}");
        }
    }

    private async Task<(bool healthy, string note)> ProbeApiAsync(CancellationToken ct)
    {
        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var resp = await client.GetAsync($"{_apiBaseUrl!.TrimEnd('/')}/health", ct);
            if (resp.IsSuccessStatusCode)
                return (false, "Observe API reachable, but event retrieval is not implemented or validated.");
            return (false, $"Observe API returned {resp.StatusCode}");
        }
        catch (Exception ex)
        {
            return (false, $"Observe API unreachable: {ex.Message}");
        }
    }
}
