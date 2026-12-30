using CornerOffice.Cockpit.Shared;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Models;

public class RolePresetsTests
{
    [Fact]
    public void Each_role_has_a_title()
    {
        Assert.Equal("Intern", Role.Intern.Title());
        Assert.Equal("Associate", Role.Associate.Title());
        Assert.Equal("Senior", Role.Senior.Title());
        Assert.Equal("Specialist", Role.Specialist.Title());
        Assert.Equal("Team Lead", Role.TeamLead.Title());
    }

    [Fact]
    public void Each_role_has_a_scope_description()
    {
        Assert.False(string.IsNullOrEmpty(Role.Intern.Scope()));
        Assert.False(string.IsNullOrEmpty(Role.Associate.Scope()));
        Assert.False(string.IsNullOrEmpty(Role.Senior.Scope()));
        Assert.False(string.IsNullOrEmpty(Role.Specialist.Scope()));
        Assert.False(string.IsNullOrEmpty(Role.TeamLead.Scope()));
    }

    [Fact]
    public void Intern_scope_mentions_read_only()
    {
        Assert.Contains("read-only", Role.Intern.Scope());
    }

    [Fact]
    public void Senior_scope_mentions_stamp_for_destructive_actions()
    {
        Assert.Contains("stamp", Role.Senior.Scope());
    }
}
