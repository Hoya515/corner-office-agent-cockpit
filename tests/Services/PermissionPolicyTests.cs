using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Engine.Services;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class PermissionPolicyTests
{
    // R2-001: The synchronous evaluator cannot perform authoritative grant
    // verification, so it MUST always deny. Use EvaluateAsync for grant-aware
    // evaluation that consults the grant store.
    private readonly PermissionPolicy _policy = new(grantStore: null);

    [Fact]
    public void Sync_evaluate_always_denies_no_grant_store()
    {
        // Every role/action/scope combination must be denied by the sync
        // evaluator because it cannot verify grants authoritatively.
        var (internRead, internReason) = _policy.Evaluate(Role.Intern, "read", "assigned",
            ProviderCapability.Observe);
        Assert.False(internRead);
        Assert.Contains("grant verification", internReason);

        var (seniorBuild, _) = _policy.Evaluate(Role.Senior, "build", "project",
            ProviderCapability.None);
        Assert.False(seniorBuild);

        var (specialistOcr, _) = _policy.Evaluate(Role.Specialist, "ocr", "ocr-domain",
            ProviderCapability.None);
        Assert.False(specialistOcr);

        var (teamLeadDelegate, _) = _policy.Evaluate(Role.TeamLead, "delegate", "team",
            ProviderCapability.None);
        Assert.False(teamLeadDelegate);

        var (unknownRole, _) = _policy.Evaluate((Role)99, "read", "assigned",
            ProviderCapability.None);
        Assert.False(unknownRole);
    }

    [Fact]
    public void Sync_evaluate_denies_unknown_action()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "nuke_orbit", "project",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("grant verification", reason);
    }

    [Fact]
    public void Sync_evaluate_denies_empty_scope()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "read", "",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("grant verification", reason);
    }

    [Fact]
    public async Task Async_evaluate_without_grant_store_denies()
    {
        var policy = new PermissionPolicy(grantStore: null);
        var (permitted, reason) = await policy.EvaluateAsync("employee-1", Role.Senior,
            "build", "project", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("No grant store configured", reason);
    }

    [Fact]
    public async Task Async_evaluate_with_grant_store_denies_when_not_granted()
    {
        var policy = new PermissionPolicy(new DenyingGrantStore());
        var (permitted, reason) = await policy.EvaluateAsync("employee-1", Role.Senior,
            "build", "project", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("No authoritative grant", reason);
    }

    [Fact]
    public async Task Async_evaluate_with_grant_store_permits_when_granted()
    {
        var policy = new PermissionPolicy(new PermittingGrantStore());
        var (permitted, reason) = await policy.EvaluateAsync("employee-1", Role.Senior,
            "build", "project", ProviderCapability.None);
        Assert.True(permitted);
        Assert.Contains("Senior: autonomous work", reason);
    }

    [Fact]
    public async Task Async_evaluate_denies_empty_principal()
    {
        var policy = new PermissionPolicy(new PermittingGrantStore());
        var (permitted, reason) = await policy.EvaluateAsync("", Role.Senior, "build",
            "project", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("Principal is required", reason);
    }

    [Fact]
    public async Task Async_evaluate_denies_empty_scope()
    {
        var policy = new PermissionPolicy(new PermittingGrantStore());
        var (permitted, reason) = await policy.EvaluateAsync("employee-1", Role.Senior,
            "build", "", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("Scope is required", reason);
    }

    [Fact]
    public async Task Async_evaluate_denies_unknown_action()
    {
        var policy = new PermissionPolicy(new PermittingGrantStore());
        var (permitted, reason) = await policy.EvaluateAsync("employee-1", Role.Senior,
            "nuke_orbit", "project", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("not recognized", reason);
    }

    [Fact]
    public async Task Async_evaluate_denies_provider_capability_missing()
    {
        var policy = new PermissionPolicy(new PermittingGrantStore());
        var (permitted, reason) = await policy.EvaluateAsync("employee-1", Role.Senior,
            "start_resume", "project", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("native permission restriction", reason);
    }

    // A grant store that denies every grant — used to verify fail-closed behavior.
    private sealed class DenyingGrantStore : IGrantStore
    {
        public Task<bool> IsGrantedAsync(string principalId, string scope, string action,
            CancellationToken ct = default) => Task.FromResult(false);
    }

    // A grant store that grants every request — used to verify grant-aware path.
    private sealed class PermittingGrantStore : IGrantStore
    {
        public Task<bool> IsGrantedAsync(string principalId, string scope, string action,
            CancellationToken ct = default) => Task.FromResult(true);
    }
}
