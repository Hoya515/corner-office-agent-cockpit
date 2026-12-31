using CornerOffice.Cockpit.Adapters.Observe;
using CornerOffice.Cockpit.Shared;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Adapters;

public class ObserveAdapterTests
{
    [Fact]
    public void Unconfigured_adapter_advertises_no_capabilities()
    {
        var adapter = new ObserveAdapter();

        Assert.Equal("Agents Observe", adapter.ProviderName);
        Assert.Equal("unpinned", adapter.Version);
        Assert.Equal(ProviderCapability.None, adapter.Capabilities);
        Assert.False(adapter.Healthy);
    }

    // R2-006: Configured but read_events not implemented → Capabilities=None.
    // Capability flags, operation availability, health, and event-reading are
    // consistent: the adapter cannot actually observe telemetry yet.
    [Fact]
    public void Configured_adapter_advertises_no_capabilities_when_read_events_not_implemented()
    {
        var adapter = new ObserveAdapter(observeDbPath: "/tmp/observe.db");

        Assert.Equal(ProviderCapability.None, adapter.Capabilities);
    }

    [Fact]
    public async Task Unconfigured_read_events_is_unsupported_with_explanation()
    {
        var adapter = new ObserveAdapter();

        var ops = await adapter.ListOperationsAsync();

        var readEvents = Assert.Single(ops, o => o.Name == "read_events");
        Assert.False(readEvents.Supported);
        Assert.Contains("not configured", readEvents.UnsupportedReason);

        foreach (var op in ops)
        {
            Assert.False(op.Supported);
            Assert.NotNull(op.UnsupportedReason);
        }
    }

    [Fact]
    public async Task Probe_health_unconfigured_reports_unhealthy()
    {
        var adapter = new ObserveAdapter();

        var health = await adapter.ProbeHealthAsync();

        Assert.False(health.Healthy);
        Assert.Equal(ProviderCapability.None, health.Capabilities);
        Assert.Contains("not configured", health.Note);
    }

    // R2-006: Configured but read_events not implemented → Capabilities=None,
    // Health=false. Capability flags, operation availability, health, and
    // event-reading results are consistent.
    [Fact]
    public async Task Probe_health_with_nonexistent_db_reports_unhealthy()
    {
        var adapter = new ObserveAdapter(observeDbPath: "/nonexistent/observe.db");

        var health = await adapter.ProbeHealthAsync();

        // Configured but read_events not implemented → Capabilities=None.
        Assert.Equal(ProviderCapability.None, health.Capabilities);
        Assert.False(health.Healthy);
        Assert.Contains("Observe database not found", health.Note);
    }

    // R2-006: ReadEventsAsync throws NotSupportedException when event retrieval
    // is unimplemented, rather than returning a successful empty collection.
    [Fact]
    public async Task Read_events_throws_not_supported_when_not_implemented()
    {
        var adapter = new ObserveAdapter();

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            adapter.ReadEventsAsync("session-1", 0));
    }

    // R2-006: Even when configured, read_events must be reported as unsupported
    // because it is not yet implemented against a real observe.db or API.
    [Fact]
    public async Task Configured_read_events_is_unsupported_with_explanation()
    {
        var adapter = new ObserveAdapter(observeDbPath: "/tmp/observe.db");

        var ops = await adapter.ListOperationsAsync();

        var readEvents = Assert.Single(ops, o => o.Name == "read_events");
        Assert.False(readEvents.Supported);
        Assert.Contains("not yet implemented", readEvents.UnsupportedReason);
        Assert.Contains("real observe.db or API", readEvents.UnsupportedReason);

        // All control operations remain unsupported.
        foreach (var op in ops)
        {
            Assert.False(op.Supported);
            Assert.NotNull(op.UnsupportedReason);
        }
    }
}
