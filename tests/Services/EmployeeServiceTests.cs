using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Xunit;

namespace CornerOffice.Cockpit.Tests.Services;

public class EmployeeServiceTests : IClassFixture<DatabaseTestFixture>
{
    private readonly DatabaseTestFixture _fixture;

    public EmployeeServiceTests(DatabaseTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Hire_and_get_employee_round_trips()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        var id = await service.HireEmployeeAsync(new Employee
        {
            EmployeeId = "emp-1",
            Name = "Claude",
            Title = "Developer",
            Role = Role.Senior,
            AvatarHint = "subtle-avatar",
            HiredOn = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero),
        });

        Assert.Equal("emp-1", id);

        var employee = await service.GetEmployeeAsync("emp-1");
        Assert.NotNull(employee);
        Assert.Equal("Claude", employee.Name);
        Assert.Equal("Developer", employee.Title);
        Assert.Equal(Role.Senior, employee.Role);
        Assert.Equal("subtle-avatar", employee.AvatarHint);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), employee.HiredOn);
        Assert.False(employee.IsArchived);
    }

    [Fact]
    public async Task Get_unknown_employee_returns_null()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        var result = await service.GetEmployeeAsync("does-not-exist");
        Assert.Null(result);
    }

    [Fact]
    public async Task List_employees_returns_only_non_archived()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        await service.HireEmployeeAsync(new Employee
        {
            EmployeeId = "emp-active",
            Name = "Active Employee",
            Role = Role.Intern,
        });
        await service.HireEmployeeAsync(new Employee
        {
            EmployeeId = "emp-archived",
            Name = "Archived Employee",
            Role = Role.Associate,
            IsArchived = true,
        });

        var active = await service.ListEmployeesAsync();
        Assert.Single(active);
        Assert.Equal("emp-active", active[0].EmployeeId);

        var all = await service.ListAllEmployeesAsync();
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public async Task Update_employee_changes_fields()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        await service.HireEmployeeAsync(new Employee
        {
            EmployeeId = "emp-1",
            Name = "Original Name",
            Role = Role.Intern,
        });

        var updated = await service.UpdateEmployeeAsync("emp-1", new Employee
        {
            EmployeeId = "emp-1",
            Name = "Updated Name",
            Role = Role.Senior,
            Title = "Senior Developer",
        });

        Assert.True(updated);

        var employee = await service.GetEmployeeAsync("emp-1");
        Assert.NotNull(employee);
        Assert.Equal("Updated Name", employee.Name);
        Assert.Equal(Role.Senior, employee.Role);
        Assert.Equal("Senior Developer", employee.Title);
    }

    [Fact]
    public async Task Update_unknown_employee_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        var updated = await service.UpdateEmployeeAsync("does-not-exist", new Employee
        {
            EmployeeId = "does-not-exist",
            Name = "Name",
            Role = Role.Intern,
        });

        Assert.False(updated);
    }

    [Fact]
    public async Task Fire_employee_archives_but_preserves_record()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        await service.HireEmployeeAsync(new Employee
        {
            EmployeeId = "emp-1",
            Name = "Employee",
            Role = Role.Specialist,
        });

        var fired = await service.FireEmployeeAsync("emp-1");
        Assert.True(fired);

        // Archived employees don't appear in ListEmployeesAsync
        var active = await service.ListEmployeesAsync();
        Assert.Empty(active);

        // But the record still exists via GetEmployeeAsync
        var employee = await service.GetEmployeeAsync("emp-1");
        Assert.NotNull(employee);
        Assert.True(employee.IsArchived);

        // And appears in ListAllEmployeesAsync
        var all = await service.ListAllEmployeesAsync();
        Assert.Single(all);
    }

    [Fact]
    public async Task Fire_unknown_employee_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        var fired = await service.FireEmployeeAsync("does-not-exist");
        Assert.False(fired);
    }

    [Fact]
    public async Task Reinstate_employee_restores_active_status()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        await service.HireEmployeeAsync(new Employee
        {
            EmployeeId = "emp-1",
            Name = "Employee",
            Role = Role.Intern,
        });
        await service.FireEmployeeAsync("emp-1");

        var reinstated = await service.ReinstateEmployeeAsync("emp-1");
        Assert.True(reinstated);

        var active = await service.ListEmployeesAsync();
        Assert.Single(active);
        Assert.False(active[0].IsArchived);
    }

    [Fact]
    public async Task Reinstate_unknown_employee_returns_false()
    {
        using var db = _fixture.CreateDatabase();
        var service = new EmployeeService(db);

        var reinstated = await service.ReinstateEmployeeAsync("does-not-exist");
        Assert.False(reinstated);
    }
}
