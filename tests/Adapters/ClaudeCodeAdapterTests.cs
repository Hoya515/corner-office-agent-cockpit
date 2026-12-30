using CornerOffice.Cockpit.Adapters.ClaudeCode;
using CornerOffice.Cockpit.Shared;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Adapters;

public class ClaudeCodeAdapterTests
{
    [Fact]
    public void Properties_expose_correct_provider_metadata()
    {
        var adapter = new ClaudeCodeAdapter();

        Assert.Equal("Claude Code", adapter.ProviderName);
        Assert.Equal("local", adapter.Version);
        // No capabilities are implemented by this adapter; observe telemetry belongs
        // to the Agents Observe adapter.
        Assert.Equal(ProviderCapability.None, adapter.Capabilities);
    }

    [Fact]
    public async Task Probe_health_reports_no_capabilities_deterministically()
    {
        var adapter = new ClaudeCodeAdapter();

        var health = await adapter.ProbeHealthAsync();

        // R2-009: This test must not depend on whether the Claude CLI is installed
        // in the environment. ProbeHealthAsync handles a missing CLI gracefully
        // without crashing, so the test passes in any environment.
        Assert.Equal(ProviderCapability.None, health.Capabilities);
        Assert.NotNull(health.Note);
        Assert.Contains("Agents Observe adapter", health.Note);
    }

    [Fact]
    public async Task List_operations_reports_start_resume_unsupported()
    {
        var adapter = new ClaudeCodeAdapter();

        var ops = await adapter.ListOperationsAsync();

        var observe = Assert.Single(ops, o => o.Name == "observe");
        Assert.False(observe.Supported);
        Assert.Contains("Agents Observe adapter", observe.UnsupportedReason);

        var startResume = Assert.Single(ops, o => o.Name == "start_resume");
        Assert.False(startResume.Supported);
        Assert.NotNull(startResume.UnsupportedReason);
        Assert.Contains("not yet implemented", startResume.UnsupportedReason);

        var gate = Assert.Single(ops, o => o.Name == "gate");
        Assert.False(gate.Supported);
        Assert.Contains("Phase 0", gate.UnsupportedReason);

        var cancel = Assert.Single(ops, o => o.Name == "cancel");
        Assert.False(cancel.Supported);
        Assert.Contains("not guaranteed stops", cancel.UnsupportedReason);
    }

    [Fact]
    public async Task Read_events_returns_empty_telemetry_handled_by_observe_adapter()
    {
        var adapter = new ClaudeCodeAdapter();

        var events = await adapter.ReadEventsAsync("session-1", 0);

        Assert.Empty(events);
    }
}
