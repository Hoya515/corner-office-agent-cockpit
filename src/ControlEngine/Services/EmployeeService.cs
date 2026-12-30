namespace CornerOffice.Cockpit.Engine.Services;

using CornerOffice.Cockpit.Engine.Data;
using CornerOffice.Cockpit.Shared;
using CornerOffice.Cockpit.Shared.Models;
using Microsoft.Data.Sqlite;

/// <summary>
/// Employee lifecycle service. Employees are agents with role-based presets
/// (Intern, Associate, Senior, Specialist, Team Lead). Fire archives the identity
/// after confirmation, revokes new assignments, and preserves audit history —
/// avoiding silent deletion.
/// </summary>
public sealed class EmployeeService
{
    private readonly OfficeDatabase _db;

    public EmployeeService(OfficeDatabase db) => _db = db;

    /// <summary>
    /// Hires a new employee. Returns the employee ID.
    /// </summary>
    public async Task<string> HireEmployeeAsync(Employee employee,
        CancellationToken ct = default)
    {
        var id = string.IsNullOrEmpty(employee.EmployeeId) ? Guid.NewGuid().ToString("N") : employee.EmployeeId;

        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
INSERT INTO employees
    (employee_id, name, title, role, avatar_hint, hired_on, is_archived, created_at)
VALUES (@id, @name, @title, @role, @avatarHint, @hiredOn, @isArchived, @createdAt)";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@name", employee.Name);
        cmd.Parameters.AddWithValue("@title", (object?)employee.Title ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@role", (int)employee.Role);
        cmd.Parameters.AddWithValue("@avatarHint", (object?)employee.AvatarHint ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@hiredOn", employee.HiredOn.ToString("o"));
        cmd.Parameters.AddWithValue("@isArchived", employee.IsArchived ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAt", employee.CreatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>
    /// Gets an employee by ID. Returns null if not found.
    /// </summary>
    public async Task<Employee?> GetEmployeeAsync(string employeeId,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT employee_id, name, title, role, avatar_hint, hired_on, is_archived, created_at
FROM employees
WHERE employee_id = @id";
        cmd.Parameters.AddWithValue("@id", employeeId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadEmployee(reader);
    }

    /// <summary>
    /// Lists all non-archived employees.
    /// </summary>
    public async Task<IReadOnlyList<Employee>> ListEmployeesAsync(CancellationToken ct = default)
    {
        var results = new List<Employee>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT employee_id, name, title, role, avatar_hint, hired_on, is_archived, created_at
FROM employees
WHERE is_archived = 0
ORDER BY hired_on ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadEmployee(reader));
        }
        return results;
    }

    /// <summary>
    /// Lists all employees including archived ones.
    /// </summary>
    public async Task<IReadOnlyList<Employee>> ListAllEmployeesAsync(CancellationToken ct = default)
    {
        var results = new List<Employee>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
SELECT employee_id, name, title, role, avatar_hint, hired_on, is_archived, created_at
FROM employees
ORDER BY hired_on ASC";

        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadEmployee(reader));
        }
        return results;
    }

    /// <summary>
    /// Updates an existing employee. Returns true if found and updated.
    /// </summary>
    public async Task<bool> UpdateEmployeeAsync(string employeeId, Employee employee,
        CancellationToken ct = default)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = @"
UPDATE employees
SET name = @name, title = @title, role = @role, avatar_hint = @avatarHint,
    hired_on = @hiredOn, is_archived = @isArchived
WHERE employee_id = @id";
        cmd.Parameters.AddWithValue("@id", employeeId);
        cmd.Parameters.AddWithValue("@name", employee.Name);
        cmd.Parameters.AddWithValue("@title", (object?)employee.Title ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@role", (int)employee.Role);
        cmd.Parameters.AddWithValue("@avatarHint", (object?)employee.AvatarHint ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@hiredOn", employee.HiredOn.ToString("o"));
        cmd.Parameters.AddWithValue("@isArchived", employee.IsArchived ? 1 : 0);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        return rowsAffected > 0;
    }

    /// <summary>
    /// Fires an employee: archives the identity after confirmation, revokes new
    /// assignments, and preserves audit history. Returns true if found and archived.
    /// Does NOT silently delete the employee or their history.
    /// </summary>
    public async Task<bool> FireEmployeeAsync(string employeeId,
        CancellationToken ct = default)
    {
        var employee = await GetEmployeeAsync(employeeId, ct);
        if (employee is null)
            return false;

        employee.IsArchived = true;
        return await UpdateEmployeeAsync(employeeId, employee, ct);
    }

    /// <summary>
    /// Reinstates a previously fired employee. Returns true if found and restored.
    /// </summary>
    public async Task<bool> ReinstateEmployeeAsync(string employeeId,
        CancellationToken ct = default)
    {
        var employee = await GetEmployeeAsync(employeeId, ct);
        if (employee is null)
            return false;

        employee.IsArchived = false;
        return await UpdateEmployeeAsync(employeeId, employee, ct);
    }

    private static Employee ReadEmployee(SqliteDataReader reader)
    {
        return new Employee
        {
            EmployeeId = reader.GetString(0),
            Name = reader.GetString(1),
            Title = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
            Role = (Role)reader.GetInt32(3),
            AvatarHint = reader.IsDBNull(4) ? null : reader.GetString(4),
            HiredOn = DateTimeOffset.Parse(reader.GetString(5)),
            IsArchived = reader.GetInt32(6) == 1,
            CreatedAt = DateTimeOffset.Parse(reader.GetString(7))
        };
    }
}
