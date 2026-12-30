using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Engine.Services;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class PermissionPolicyScopeTests
{
    private readonly PermissionPolicy _policy = new();

    [Fact]
    public void Intern_read_only_without_assigned_scope_is_denied()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Intern, "read", "",
            ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("Scope is required", reason);
    }

    [Fact]
    public void Intern_read_only_with_wildcard_scope_is_denied()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Intern, "read", "*",
            ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("not within assigned scope", reason);
    }

    [Fact]
    public void Intern_read_only_with_assigned_scope_is_permitted()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Intern, "read", "assigned-1",
            ProviderCapability.Observe);
        Assert.True(permitted);
    }

    [Fact]
    public void Associate_edit_with_generic_scope_is_denied()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Associate, "edit", "all",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("preauthorized scope", reason);
    }

    [Fact]
    public void Senior_deploy_with_scope_deploy_is_denied()
    {
        // The action name used as scope is generic, not a project boundary.
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "deploy", "deploy",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("stamp", reason);
    }

    [Fact]
    public void Specialist_ocr_with_scope_ocr_domain_is_permitted()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Specialist, "ocr", "ocr-domain",
            ProviderCapability.None);
        Assert.True(permitted);
    }

    [Fact]
    public void Specialist_ocr_with_scope_ocr_is_denied()
    {
        // Scope "ocr" (the action name itself) is not a valid domain.
        var (permitted, reason) = _policy.Evaluate(Role.Specialist, "ocr", "ocr",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("not the domain for action", reason);
    }

    [Fact]
    public void Specialist_undeclared_action_is_denied()
    {
        // "deploy" is not a recognized specialist domain action.
        var (permitted, reason) = _policy.Evaluate(Role.Specialist, "deploy", "deploy-domain",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("not within any recognized specialist domain", reason);
    }

    [Fact]
    public void Unknown_action_is_denied_even_with_provider_capability()
    {
        // "frobnicate" is not a known action; role presets don't list it.
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "frobnicate", "project-1",
            ProviderCapability.All);
        Assert.False(permitted);
    }

    [Fact]
    public void Unknown_role_is_denied()
    {
        // (Role)999 is not a defined role.
        var (permitted, reason) = _policy.Evaluate((Role)999, "read", "project-1",
            ProviderCapability.Observe);
        Assert.False(permitted);
        Assert.Contains("Unknown role", reason);
    }

    [Fact]
    public void Provider_capability_denial_overrides_role_permission()
    {
        // Intern read-only would normally be permitted, but the provider lacks Observe.
        var (permitted, reason) = _policy.Evaluate(Role.Intern, "read", "assigned-1",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("native permission restriction", reason);
    }

    [Fact]
    public void TeamLead_structural_change_requires_stamp_even_with_scope()
    {
        var (permitted, reason) = _policy.Evaluate(Role.TeamLead, "spawn", "team-1",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("stamp", reason);
    }
}
