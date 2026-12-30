using CornerOffice.Cockpit.Adapters.Observe;
using CornerOffice.Cockpit.Shared;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Adapters;

public class ObserveAdapterTests
{
    [Fact]
    public void Properties_expose_correct_provider_metadata()
    {
        var adapter = new ObserveAdapter();

        Assert.Equal("Agents Observe", adapter.ProviderName);
        Assert.Equal("unpinned", adapter.Version);
        Assert.Equal(ProviderCapability.Observe, adapter.Capabilities);
        Assert.False(adapter.Healthy);
    }

    [Fact]
    public async Task List_operations_only_supports_read_events()
    {
        var adapter = new ObserveAdapter();

        var ops = await adapter.ListOperationsAsync();

        var readEvents = Assert.Single(ops, o => o.Name == "read_events");
        Assert.True(readEvents.Supported);

        foreach (var op in ops)
        {
            if (op.Name != "read_events")
            {
                Assert.False(op.Supported);
                Assert.NotNull(op.UnsupportedReason);
            }
        }
    }

    [Fact]
    public async Task Probe_health_with_no_configuration_reports_unhealthy()
    {
        var adapter = new ObserveAdapter();

        var health = await adapter.ProbeHealthAsync();

        Assert.False(health.Healthy);
        Assert.Contains("No observe.db path or API base URL configured", health.Note);
        Assert.Equal(ProviderCapability.Observe, health.Capabilities);
    }

    [Fact]
    public async Task Probe_health_with_missing_db_path_reports_unhealthy()
    {
        var adapter = new ObserveAdapter(observeDbPath: "/nonexistent/observe.db");

        var health = await adapter.ProbeHealthAsync();

        Assert.False(health.Healthy);
        Assert.Contains("Observe database not found", health.Note);
    }

    [Fact]
    public async Task Read_events_returns_empty_when_not_configured()
    {
        var adapter = new ObserveAdapter();

        var events = await adapter.ReadEventsAsync("session-1", 0);

        Assert.Empty(events);
    }
}
