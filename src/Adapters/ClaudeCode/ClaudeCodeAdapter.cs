namespace CornerOffice.Cockpit.Adapters.ClaudeCode;

using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Shared.Models;

/// <summary>
/// Claude Code local provider adapter. Validates start/resume, gate, cancel,
/// message, and acknowledgement separately. Native provider permission restrictions are
/// always authoritative and cannot be broadened by a cockpit stamp; unsupported
/// capabilities stay disabled with an explanation.
///
/// Capabilities are advertised only for operations the adapter actually implements.
/// Telemetry reads belong to the Agents Observe adapter; this control adapter
/// implements no operations itself. The Claude CLI version probe confirms the CLI
/// is present; it does NOT mean start/resume is implemented. Until start/resume is
/// built against the provider's native control surface, that operation is reported
/// as unsupported.
/// </summary>
public sealed class ClaudeCodeAdapter : IProviderAdapter
{
    public string ProviderName => "Claude Code";
    public string Version => "local";

    // No capabilities are implemented by this adapter: observe telemetry is read
    // through the Agents Observe adapter, and start/resume plus the control surface
    // are not yet implemented. Advertising Observe here would let callers (and
    // PermissionPolicy) treat this adapter as a telemetry source it is not.
    public ProviderCapability Capabilities => ProviderCapability.None;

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
        var notes = new List<string>
        {
            "observe: not implemented in this adapter — telemetry reads are handled by the Agents Observe adapter; no operations advertised"
        };

        bool cliAvailable;
        try
        {
            cliAvailable = IsClaudeCliAvailable(ct);
        }
        catch
        {
            cliAvailable = false;
        }

        if (cliAvailable)
        {
            notes.Add("start/resume: Claude CLI present on PATH but not yet implemented; operation unsupported");
        }
        else
        {
            notes.Add("start/resume: Claude CLI not found on PATH; operation unsupported");
        }

        // Gate/cancel/message/acknowledge: control surface of the local provider.
        // These depend on provider-native approval/interrupt capabilities which must be
        // validated in Phase 0; report as unsupported until proven.
        notes.Add("gate: provider-native approval gate not yet validated (Phase 0)");
        notes.Add("cancel: cancellation requests are not guaranteed stops or rollbacks");
        notes.Add("message: intercom via authenticated provider adapter not yet implemented");
        notes.Add("acknowledge: acknowledgement semantics not yet validated");

        _healthy = false;
        _healthNote = string.Join("; ", notes);

        return Task.FromResult(new ProviderHealth
        {
            Healthy = false,
            Note = _healthNote,
            Capabilities = Capabilities,
            ProbedAt = DateTimeOffset.UtcNow
        });
    }

    public Task<IReadOnlyList<ProviderOperation>> ListOperationsAsync(CancellationToken ct = default)
    {
        var cliAvailable = IsClaudeCliAvailable(default);

        return Task.FromResult<IReadOnlyList<ProviderOperation>>(new List<ProviderOperation>
        {
            new() { Name = "observe", Supported = false,
                UnsupportedReason = "telemetry reads belong to the Agents Observe adapter; this control adapter implements no operations" },
            new() { Name = "start_resume", Supported = false,
                UnsupportedReason = cliAvailable
                    ? "Claude CLI present but start/resume not yet implemented (Phase 0 deferred)"
                    : "Claude CLI not available on PATH" },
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
        throw new NotSupportedException("Claude Code telemetry is not implemented in this adapter.");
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
