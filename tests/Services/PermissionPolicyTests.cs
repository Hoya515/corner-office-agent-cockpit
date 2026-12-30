using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Engine.Services;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class PermissionPolicyTests
{
    private readonly PermissionPolicy _policy = new();

    [Fact]
    public void Intern_read_only_within_scope_is_permitted()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Intern, "read", "assigned",
            ProviderCapability.Observe);
        Assert.True(permitted);
        Assert.Contains("read-only", reason);
    }

    [Fact]
    public void Intern_mutation_without_explicit_authorization_is_denied()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Intern, "delete", "assigned",
            ProviderCapability.Cancel);
        Assert.False(permitted);
        Assert.Contains("explicit authorization", reason);
    }

    [Fact]
    public void Associate_non_critical_write_within_scope_is_permitted()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Associate, "edit", "non-critical",
            ProviderCapability.None);
        Assert.True(permitted);
    }

    [Fact]
    public void Associate_export_requires_stamp()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Associate, "export", "non-critical",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("stamp", reason);
    }

    [Fact]
    public void Senior_autonomous_within_project_is_permitted()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "build", "project",
            ProviderCapability.None);
        Assert.True(permitted);
    }

    [Fact]
    public void Senior_deploy_requires_stamp()
    {
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "deploy", "project",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("stamp", reason);
    }

    [Fact]
    public void Provider_capability_is_authoritative()
    {
        // Even a Senior cannot start_resume if the provider doesn't support it.
        var (permitted, reason) = _policy.Evaluate(Role.Senior, "start_resume", "project",
            ProviderCapability.None);
        Assert.False(permitted);
        Assert.Contains("native permission restriction", reason);
    }

    [Fact]
    public void Specialist_within_domain_is_permitted_outside_domain_denied()
    {
        var (within, withinReason) = _policy.Evaluate(Role.Specialist, "ocr", "ocr-domain",
            ProviderCapability.None);
        Assert.True(within);

        var (outside, outsideReason) = _policy.Evaluate(Role.Specialist, "deploy", "project",
            ProviderCapability.None);
        Assert.False(outside);
        Assert.Contains("not within any recognized specialist domain", outsideReason);
    }

    [Fact]
    public void TeamLead_supervision_permitted_structural_change_requires_stamp()
    {
        var (supervise, _) = _policy.Evaluate(Role.TeamLead, "delegate", "team",
            ProviderCapability.None);
        Assert.True(supervise);

        var (spawn, reason) = _policy.Evaluate(Role.TeamLead, "spawn", "team",
            ProviderCapability.None);
        Assert.False(spawn);
        Assert.Contains("stamp", reason);
    }
}
