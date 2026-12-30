namespace CornerOffice.Cockpit.Adapters.ClaudeCode;

using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Claude Code local provider adapter. Validates start/resume, observe, gate, cancel,
/// message, and acknowledgement separately. Native provider permission restrictions are
/// always authoritative and cannot be broadened by a cockpit stamp; unsupported
/// capabilities stay disabled with an explanation.
/// </summary>
public sealed class ClaudeCodeAdapter : IProviderAdapter
{
    public string ProviderName => "Claude Code";
    public string Version => "local";
    public ProviderCapability Capabilities { get; private set; } = ProviderCapability.Observe;
    public bool Healthy => _healthy;
    public string? HealthNote => _healthNote;

    private bool _healthy;
    private string? _healthNote;
    private readonly string? _claudeCliPath;

    public ClaudeCodeAdapter(string? claudeCliPath = null)
    {
        _claudeCliPath = claudeCliPath;
    }

    public Task<ProviderHealth> ProbeHealthAsync(CancellationToken ct = default)
    {
        var caps = ProviderCapability.Observe;
        var notes = new List<string>
        {
            "observe: telemetry capture via Agents Observe hooks"
        };

        // Start/resume: is the Claude CLI available to spawn/resume sessions?
        bool cliAvailable = IsClaudeCliAvailable(ct);
        if (cliAvailable)
        {
            caps = caps | ProviderCapability.StartResume;
            notes.Add("start/resume: Claude CLI available");
        }
        else
        {
            notes.Add("start/resume: Claude CLI not found on PATH");
        }

        // Gate/cancel/message/acknowledge: control surface of the local provider.
        // These depend on provider-native approval/interrupt capabilities which must be
        // validated in Phase 0; report as unsupported until proven.
        notes.Add("gate: awaiting provider-native approval gate validation");
        notes.Add("cancel: cancellation requests are not guaranteed stops");
        notes.Add("message: intercom via authenticated provider adapter");
        notes.Add("acknowledge: acknowledgement semantics to be validated");

        _healthy = cliAvailable;
        _healthNote = string.Join("; ", notes);
        Capabilities = caps;

        return Task.FromResult(new ProviderHealth
        {
            Healthy = _healthy,
            Note = _healthNote,
            Capabilities = caps,
            ProbedAt = DateTimeOffset.UtcNow
        });
    }

    public Task<IReadOnlyList<ProviderOperation>> ListOperationsAsync(CancellationToken ct = default)
    {
        return Task.FromResult<IReadOnlyList<ProviderOperation>>(new List<ProviderOperation>
        {
            new() { Name = "observe", Supported = true },
            new() { Name = "start_resume", Supported = Capabilities.HasFlag(ProviderCapability.StartResume),
                UnsupportedReason = Capabilities.HasFlag(ProviderCapability.StartResume) ? null : "Claude CLI not available" },
            new() { Name = "gate", Supported = false,
                UnsupportedReason = "provider-native approval gate not yet validated (Phase 0)" },
            new() { Name = "cancel", Supported = false,
                UnsupportedReason = "cancellation requests are not guaranteed stops or rollbacks" },
            new() { Name = "message", Supported = false,
                UnsupportedReason = "authenticated provider adapter not yet implemented" },
            new() { Name = "acknowledge", Supported = false,
                UnsupportedReason = "acknowledgement semantics not yet validated" },
        });
    }

    public Task<IReadOnlyList<EventDto>> ReadEventsAsync(string sessionId, long afterCursor,
        CancellationToken ct = default)
    {
        // Claude Code telemetry flows through the Observe adapter; this control adapter
        // does not duplicate telemetry reads.
        return Task.FromResult<IReadOnlyList<EventDto>>(Array.Empty<EventDto>());
    }

    private bool IsClaudeCliAvailable(CancellationToken ct)
    {
        try
        {
            var path = _claudeCliPath ?? "claude";
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                ArgumentList = { "--version" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc == null) return false;
            var exited = proc.WaitForExit(5000);
            return exited && proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
