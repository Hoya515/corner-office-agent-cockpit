using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Contracts;
using CornerOffice.Cockpit.Engine.Services;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class PermissionPolicyScopeTests
{
    private readonly PermissionPolicy _syncPolicy = new();
    private readonly PermissionPolicy _asyncPolicy = new(new PermittingGrantStore());

    // R2-001: Sync Evaluate always denies (no authoritative grant verification).
    // Scope/role preset logic is tested via EvaluateAsync with a grant store.

    [Fact]
    public void Sync_evaluate_always_denies()
    {
        var (permitted, reason) = _syncPolicy.Evaluate(Role.Intern, "read", "assigned-1",
            ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("grant verification", reason);
    }

    [Fact]
    public async Task Intern_read_only_with_assigned_scope_is_permitted()
    {
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Intern,
            "read", "assigned-1", ProviderCapability.Observe);
        Assert.True(permitted);
        Assert.Contains("Intern:", reason);
    }

    [Fact]
    public async Task Intern_read_only_without_assigned_scope_is_denied()
    {
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Intern,
            "read", "", ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("Scope is required", reason);
    }

    [Fact]
    public async Task Intern_read_only_with_wildcard_scope_is_denied()
    {
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Intern,
            "read", "*", ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("not within assigned scope", reason);
    }

    [Fact]
    public async Task Associate_edit_with_generic_scope_is_denied()
    {
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Associate,
            "edit", "all", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("preauthorized scope", reason);
    }

    [Fact]
    public async Task Senior_deploy_with_scope_deploy_is_denied()
    {
        // The action name used as scope is generic, not a project boundary.
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Senior,
            "deploy", "deploy", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("stamp", reason);
    }

    [Fact]
    public async Task Specialist_ocr_with_scope_ocr_domain_is_permitted()
    {
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Specialist,
            "ocr", "ocr-domain", ProviderCapability.None);
        Assert.True(permitted);
    }

    [Fact]
    public async Task Specialist_ocr_with_scope_ocr_is_denied()
    {
        // Scope "ocr" (the action name itself) is not a valid domain.
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Specialist,
            "ocr", "ocr", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("not the domain for action", reason);
    }

    [Fact]
    public async Task Specialist_undeclared_action_is_denied()
    {
        // "deploy" is not a recognized specialist domain action.
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Specialist,
            "deploy", "deploy-domain", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("not within any recognized specialist domain", reason);
    }

    [Fact]
    public async Task Unknown_action_is_denied_even_with_provider_capability()
    {
        // "frobnicate" is not a known action; role presets don't list it.
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Senior,
            "frobnicate", "project-1", ProviderCapability.All);
        Assert.False(permitted);
    }

    [Fact]
    public async Task Unknown_role_is_denied()
    {
        // (Role)999 is not a defined role.
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", (Role)999,
            "read", "project-1", ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("Unknown role", reason);
    }

    [Fact]
    public async Task Provider_capability_denial_overrides_role_permission()
    {
        // Intern read-only would normally be permitted, but the provider lacks Observe.
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.Intern,
            "read", "assigned-1", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("native permission restriction", reason);
    }

    [Fact]
    public async Task TeamLead_structural_change_requires_stamp_even_with_scope()
    {
        var (permitted, reason) = await _asyncPolicy.EvaluateAsync("employee-1", Role.TeamLead,
            "spawn", "team-1", ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("stamp", reason);
    }

    // A grant store that grants every request — used to verify role preset logic.
    private sealed class PermittingGrantStore : IGrantStore
    {
        public Task<bool> IsGrantedAsync(string principalId, string scope, string action,
            CancellationToken ct = default) => Task.FromResult(true);
    }
}
