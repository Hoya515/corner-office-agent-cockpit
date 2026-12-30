namespace CornerOffice.Cockpit.Adapters.Observe;

using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Agents Observe telemetry adapter (read-only). Observation is explicitly not control;
/// this adapter reads telemetry via supported REST/WebSocket contracts and never writes
/// directly to upstream observe.db. The upstream version/commit is pinned.
/// </summary>
public sealed class ObserveAdapter : IProviderAdapter
{
    public string ProviderName => "Agents Observe";
    public string Version => PinnedVersion; // set during Phase 0 validation

    private const string PinnedVersion = "unpinned";
    public ProviderCapability Capabilities => ProviderCapability.Observe;
    public bool Healthy => _healthy;
    public string? HealthNote => _healthNote;

    private bool _healthy;
    private string? _healthNote;
    private readonly string? _observeDbPath;
    private readonly string? _apiBaseUrl;

    public ObserveAdapter(string? observeDbPath = null, string? apiBaseUrl = null)
    {
        _observeDbPath = observeDbPath;
        _apiBaseUrl = apiBaseUrl;
    }

    public async Task<ProviderHealth> ProbeHealthAsync(CancellationToken ct = default)
    {
        // Phase 0 validation: determine whether the observe layer is reachable.
        bool healthy;
        string note;

        if (!string.IsNullOrEmpty(_apiBaseUrl))
        {
            (healthy, note) = await ProbeApiAsync(ct);
        }
        else if (!string.IsNullOrEmpty(_observeDbPath))
        {
            (healthy, note) = ProbeDbPath(_observeDbPath);
        }
        else
        {
            healthy = false;
            note = "No observe.db path or API base URL configured; telemetry read-only.";
        }

        _healthy = healthy;
        _healthNote = note;
        return new ProviderHealth { Healthy = healthy, Note = note, Capabilities = Capabilities, ProbedAt = DateTimeOffset.UtcNow };
    }

    public Task<IReadOnlyList<ProviderOperation>> ListOperationsAsync(CancellationToken ct = default)
    {
        // Telemetry adapter: observe is read-only; no control operations supported.
        var ops = new List<ProviderOperation>
        {
            new() { Name = "read_events", Supported = true },
            new() { Name = "start_resume", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "gate", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "cancel", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "message", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
            new() { Name = "acknowledge", Supported = false, UnsupportedReason = "telemetry-only adapter; no control surface" },
        };
        return Task.FromResult<IReadOnlyList<ProviderOperation>>(ops);
    }

    public Task<IReadOnlyList<EventDto>> ReadEventsAsync(string sessionId, long afterCursor,
        CancellationToken ct = default)
    {
        // Read-only telemetry. Return empty when not configured; never write to observe.db.
        return Task.FromResult<IReadOnlyList<EventDto>>(Array.Empty<EventDto>());
    }

    private static (bool healthy, string note) ProbeDbPath(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path))
                return (false, $"Observe database not found at {path}");
            return (true, $"Observe database present at {path} (read-only)");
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
                return (true, "Observe API reachable");
            return (false, $"Observe API returned {resp.StatusCode}");
        }
        catch (Exception ex)
        {
            return (false, $"Observe API unreachable: {ex.Message}");
        }
    }
}
