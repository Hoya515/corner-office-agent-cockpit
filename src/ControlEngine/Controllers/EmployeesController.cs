using CornerOffice.Cockpit.Engine.Services;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace CornerOffice.Cockpit.Engine.Controllers;

/// <summary>
/// Employee lifecycle endpoints. Employees are agents with role-based presets.
/// Fire archives the identity; it is never silently deleted.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class EmployeesController : ControllerBase
{
    private readonly EmployeeService _employeeService;

    public EmployeesController(EmployeeService employeeService) => _employeeService = employeeService;

    /// <summary>
    /// Hires a new employee.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<string>> HireEmployee([FromBody] Employee employee,
        CancellationToken ct = default)
    {
        var id = await _employeeService.HireEmployeeAsync(employee, ct);
        return CreatedAtAction(nameof(GetEmployee), new { employeeId = id }, id);
    }

    /// <summary>
    /// Gets an employee by ID.
    /// </summary>
    [HttpGet("{employeeId}")]
    public async Task<ActionResult<Employee>> GetEmployee(string employeeId,
        CancellationToken ct = default)
    {
        var employee = await _employeeService.GetEmployeeAsync(employeeId, ct);
        if (employee is null)
            return NotFound();
        return employee;
    }

    /// <summary>
    /// Lists all non-archived employees.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Employee>>> ListEmployees(CancellationToken ct = default)
    {
        var employees = await _employeeService.ListEmployeesAsync(ct);
        return Ok(employees);
    }

    /// <summary>
    /// Updates an existing employee.
    /// </summary>
    [HttpPut("{employeeId}")]
    public async Task<ActionResult> UpdateEmployee(string employeeId, [FromBody] Employee employee,
        CancellationToken ct = default)
    {
        var updated = await _employeeService.UpdateEmployeeAsync(employeeId, employee, ct);
        if (!updated)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Fires an employee (archives identity, preserves audit history).
    /// </summary>
    [HttpPost("{employeeId}/fire")]
    public async Task<ActionResult> FireEmployee(string employeeId, CancellationToken ct = default)
    {
        var fired = await _employeeService.FireEmployeeAsync(employeeId, ct);
        if (!fired)
            return NotFound();
        return NoContent();
    }

    /// <summary>
    /// Reinstates a previously fired employee.
    /// </summary>
    [HttpPost("{employeeId}/reinstate")]
    public async Task<ActionResult> ReinstateEmployee(string employeeId, CancellationToken ct = default)
    {
        var reinstated = await _employeeService.ReinstateEmployeeAsync(employeeId, ct);
        if (!reinstated)
            return NotFound();
        return NoContent();
    }
}
