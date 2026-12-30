using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class ProjectServiceTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public ProjectServiceTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Create_and_get_project_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        var id = await service.CreateProjectAsync(new Project
        {
            ProjectId = "proj-1",
            Name = "TCG Companion",
            Description = "Offline Windows companion for Pokémon TCG",
            CanonicalRepository = "https://github.com/Hoya515/tcg-companion",
            WorkingRoot = "/e/tcg-companion",
            Roadmap = "2026 Q4 release",
            Policies = "no-credentials-in-commits",
            Budget = 5000m,
        });

        Assert.Equal("proj-1", id);

        var project = await service.GetProjectAsync("proj-1");
        Assert.NotNull(project);
        Assert.Equal("TCG Companion", project.Name);
        Assert.Equal("Offline Windows companion for Pokémon TCG", project.Description);
        Assert.Equal("https://github.com/Hoya515/tcg-companion", project.CanonicalRepository);
        Assert.Equal("/e/tcg-companion", project.WorkingRoot);
        Assert.Equal("2026 Q4 release", project.Roadmap);
        Assert.Equal("no-credentials-in-commits", project.Policies);
        Assert.Equal(5000m, project.Budget);
        Assert.False(project.IsArchived);
    }

    [Fact]
    public async Task Get_unknown_project_returns_null()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        var result = await service.GetProjectAsync("does-not-exist");
        Assert.Null(result);
    }

    [Fact]
    public async Task List_projects_returns_only_non_archived()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        await service.CreateProjectAsync(new Project
        {
            ProjectId = "proj-active",
            Name = "Active Project",
        });
        await service.CreateProjectAsync(new Project
        {
            ProjectId = "proj-archived",
            Name = "Archived Project",
            IsArchived = true,
        });

        var active = await service.ListProjectsAsync();
        Assert.Single(active);
        Assert.Equal("proj-active", active[0].ProjectId);

        var all = await service.ListAllProjectsAsync();
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public async Task Update_project_changes_fields()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        await service.CreateProjectAsync(new Project
        {
            ProjectId = "proj-1",
            Name = "Original Name",
            Budget = 1000m,
        });

        var updated = await service.UpdateProjectAsync("proj-1", new Project
        {
            ProjectId = "proj-1",
            Name = "Updated Name",
            Budget = 2000m,
        });

        Assert.True(updated);

        var project = await service.GetProjectAsync("proj-1");
        Assert.NotNull(project);
        Assert.Equal("Updated Name", project.Name);
        Assert.Equal(2000m, project.Budget);
    }

    [Fact]
    public async Task Update_unknown_project_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        var updated = await service.UpdateProjectAsync("does-not-exist", new Project
        {
            ProjectId = "does-not-exist",
            Name = "Name",
        });

        Assert.False(updated);
    }

    [Fact]
    public async Task Archive_and_restore_project()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        await service.CreateProjectAsync(new Project
        {
            ProjectId = "proj-1",
            Name = "Project",
        });

        var archived = await service.ArchiveProjectAsync("proj-1");
        Assert.True(archived);

        var active = await service.ListProjectsAsync();
        Assert.Empty(active);

        var restored = await service.RestoreProjectAsync("proj-1");
        Assert.True(restored);

        active = await service.ListProjectsAsync();
        Assert.Single(active);
    }

    [Fact]
    public async Task Archive_unknown_project_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        var service = new ProjectService(db);

        var archived = await service.ArchiveProjectAsync("does-not-exist");
        Assert.False(archived);
    }
}
