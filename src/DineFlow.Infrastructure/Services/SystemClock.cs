using DineFlow.Application.Abstractions;
using DineFlow.Application.Security;
using DineFlow.Domain.Enums;

namespace DineFlow.Infrastructure.Services;

/// <summary>Production clock. Tests substitute a fake implementation through DI.</summary>
public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;

    public DateTime LocalNow => DateTime.Now;

    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
}

/// <summary>
/// Ambient session of the operator signed in at this till. The POS window sets it after a
/// successful login; every service reads permissions from here instead of trusting the UI.
/// </summary>
public sealed class UserContext : IUserContext
{
    private readonly HashSet<string> _permissions = new(StringComparer.OrdinalIgnoreCase);

    public Guid? EmployeeId { get; private set; }
    public string? EmployeeName { get; private set; }
    public Guid? BranchId { get; private set; }
    public string? Role { get; private set; }

    public bool HasPermission(string permission) => _permissions.Contains(permission);

    public void SignIn(Guid employeeId, string employeeName, Guid branchId, string role, IEnumerable<string> permissions)
    {
        EmployeeId = employeeId;
        EmployeeName = employeeName;
        BranchId = branchId;
        Role = role;

        _permissions.Clear();
        if (permissions is not null)
            foreach (var permission in permissions)
                if (!string.IsNullOrWhiteSpace(permission))
                    _permissions.Add(permission);

        // Defensive: always reconcile against the canonical matrix, never the caller's list alone.
        if (Enum.TryParse<EmployeeRole>(role, true, out var parsed))
            foreach (var permission in Permissions.ForRole(parsed))
                _permissions.Add(permission);
    }

    public void SignOut()
    {
        EmployeeId = null;
        EmployeeName = null;
        BranchId = null;
        Role = null;
        _permissions.Clear();
    }
}
