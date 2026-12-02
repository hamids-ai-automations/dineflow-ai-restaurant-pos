using DineFlow.Domain.Common;
using DineFlow.Domain.Enums;

namespace DineFlow.Domain.Entities;

/// <summary>
/// Restaurant staff member. Passwords are never stored in clear text: a PBKDF2 hash and a
/// per-user salt are persisted instead (see <c>PasswordHasher</c> in the Application layer).
/// </summary>
public class Employee : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public string Role { get; set; } = nameof(EmployeeRole.Waiter);
    /// <summary>Short PIN used to authorise manager-override actions at the till.</summary>
    public string PinHash { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public decimal HourlyRate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginUtc { get; set; }

    public EmployeeRole RoleValue =>
        Enum.TryParse<EmployeeRole>(Role, true, out var parsed) ? parsed : EmployeeRole.Waiter;
}

/// <summary>Clock-in / clock-out record used for attendance and payroll support.</summary>
public class Shift : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public DateTime ClockInUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ClockOutUtc { get; set; }
    public string? Notes { get; set; }

    public TimeSpan Duration => (ClockOutUtc ?? DateTime.UtcNow) - ClockInUtc;
}

/// <summary>Append-only audit trail for security-sensitive operations.</summary>
public class AuditLog : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid? EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityName { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public string Severity { get; set; } = "Information";
}

/// <summary>Key/value configuration scoped per branch.</summary>
public class BranchSetting : EntityBase, IBranchScoped
{
    public Guid BranchId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
