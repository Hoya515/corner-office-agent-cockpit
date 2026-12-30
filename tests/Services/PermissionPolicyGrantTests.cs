using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Engine.Services;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

/// <summary>
/// Test double for IGrantStore — configurable grant/deny responses.
/// </summary>
public sealed class TestGrantStore : IGrantStore
{
    private readonly HashSet<(string Principal, string Scope, string Action)> _grants = new();
    private readonly bool _denyAll;

    public TestGrantStore(bool denyAll = false) => _denyAll = denyAll;

    public void Grant(string principal, string scope, string action) =>
        _grants.Add((principal, scope, action));

    public Task<bool> IsGrantedAsync(string principalId, string scope, string action,
        CancellationToken ct = default)
    {
        if (_denyAll)
            return Task.FromResult(false);
        return Task.FromResult(_grants.Contains((principalId, scope, action)));
    }
}

public class PermissionPolicyGrantTests
{
    [Fact]
    public async Task With_grant_store_granting_access_is_permitted()
    {
        var store = new TestGrantStore();
        store.Grant("employee-1", "project-1", "read");

        var policy = new PermissionPolicy(store);
        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "read",
            "project-1", ProviderCapability.Observe);

        Assert.True(result.Permitted);
        Assert.Contains("Intern:", result.Reason);
    }

    [Fact]
    public async Task With_grant_store_denying_access_is_denied_even_if_role_permits()
    {
        var store = new TestGrantStore();
        // No grant registered — employee-1 is not granted "read" on "project-1".

        var policy = new PermissionPolicy(store);
        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "read",
            "project-1", ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("No authoritative grant", result.Reason);
    }

    [Fact]
    public async Task Without_grant_store_grant_aware_evaluation_fails_closed()
    {
        var policy = new PermissionPolicy(); // no grant store

        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "read",
            "project-1", ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("No grant store configured", result.Reason);
    }

    [Fact]
    public async Task Wrong_target_scope_is_denied_by_grant_store()
    {
        var store = new TestGrantStore();
        store.Grant("employee-1", "project-1", "read");

        var policy = new PermissionPolicy(store);
        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "read",
            "project-2", ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("No authoritative grant", result.Reason);
    }

    [Fact]
    public async Task Wrong_action_is_denied_by_grant_store()
    {
        var store = new TestGrantStore();
        // Grant "read" but the action is "edit" — Associate role preset permits
        // non-critical edit within preauthorized scope, but grant store denies
        // because no grant for "edit" exists.
        store.Grant("employee-1", "project-1", "read");

        var policy = new PermissionPolicy(store);
        var result = await policy.EvaluateAsync("employee-1", Role.Associate, "edit",
            "project-1", ProviderCapability.None);

        Assert.False(result.Permitted);
        Assert.Contains("No authoritative grant", result.Reason);
    }

    [Fact]
    public async Task Wrong_principal_is_denied_by_grant_store()
    {
        var store = new TestGrantStore();
        store.Grant("employee-1", "project-1", "read");

        var policy = new PermissionPolicy(store);
        var result = await policy.EvaluateAsync("employee-2", Role.Intern, "read",
            "project-1", ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("No authoritative grant", result.Reason);
    }

    [Fact]
    public async Task Provider_denial_overrides_grant()
    {
        var store = new TestGrantStore();
        store.Grant("employee-1", "project-1", "read");

        var policy = new PermissionPolicy(store);
        // Provider lacks Observe capability — denied even though grant exists.
        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "read",
            "project-1", ProviderCapability.None);

        Assert.False(result.Permitted);
        Assert.Contains("native permission restriction", result.Reason);
    }

    [Fact]
    public async Task Generic_scope_is_denied_even_with_grant()
    {
        var store = new TestGrantStore();
        store.Grant("employee-1", "*", "read");

        var policy = new PermissionPolicy(store);
        // "*" is rejected by IsWildcardOrGeneric before grant check.
        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "read",
            "*", ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("not within assigned scope", result.Reason);
    }

    [Fact]
    public async Task Mismatched_role_is_denied_even_with_grant()
    {
        var store = new TestGrantStore();
        store.Grant("employee-1", "project-1", "deploy");

        var policy = new PermissionPolicy(store);
        // Intern cannot deploy regardless of grant — role preset denies first.
        var result = await policy.EvaluateAsync("employee-1", Role.Intern, "deploy",
            "project-1", ProviderCapability.None);

        Assert.False(result.Permitted);
        // Role preset denial comes before grant check.
        Assert.DoesNotContain("No authoritative grant", result.Reason);
    }

    [Fact]
    public void Synchronous_Evaluate_with_grant_store_denies_bypass()
    {
        // R2-001: Synchronous evaluation cannot perform authoritative grant
        // verification — it always denies, even with a grant store configured.
        var policy = new PermissionPolicy(new TestGrantStore());
        var result = policy.Evaluate(Role.Intern, "read", "assigned-1",
            ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("grant verification", result.Reason);
    }

    [Fact]
    public void Synchronous_Evaluate_without_grant_store_denies()
    {
        // R2-001: Without a grant store, sync Evaluate also denies — it cannot
        // verify grants authoritatively.
        var policy = new PermissionPolicy();
        var result = policy.Evaluate(Role.Intern, "read", "assigned-1",
            ProviderCapability.Observe);

        Assert.False(result.Permitted);
        Assert.Contains("grant verification", result.Reason);
    }

    [Fact]
    public async Task Empty_principal_id_is_denied_by_grant_store()
    {
        var store = new TestGrantStore();
        var policy = new PermissionPolicy(store);

        var result = await policy.EvaluateAsync("", Role.Intern, "read",
            "project-1", ProviderCapability.Observe);

        Assert.False(result.Permitted);
    }
}
