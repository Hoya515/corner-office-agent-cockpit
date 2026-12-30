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
        Assert.Equal(ProviderCapability.Observe, adapter.Capabilities);
        Assert.False(adapter.Healthy); // Claude CLI not available in test env
    }

    [Fact]
    public async Task Probe_health_reports_observe_capability_and_cli_status()
    {
        var adapter = new ClaudeCodeAdapter();

        var health = await adapter.ProbeHealthAsync();

        Assert.True(health.Capabilities.HasFlag(ProviderCapability.Observe));
        Assert.NotNull(health.Note);
        Assert.Contains("observe", health.Note);
    }

    [Fact]
    public async Task List_operations_reports_start_resume_unsupported_without_cli()
    {
        var adapter = new ClaudeCodeAdapter();

        var ops = await adapter.ListOperationsAsync();

        var observe = Assert.Single(ops, o => o.Name == "observe");
        Assert.True(observe.Supported);

        var startResume = Assert.Single(ops, o => o.Name == "start_resume");
        Assert.False(startResume.Supported);
        Assert.Contains("Claude CLI not available", startResume.UnsupportedReason);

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
