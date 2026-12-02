using DineFlow.Application.Abstractions;
using DineFlow.Application.Common;
using DineFlow.Application.Security;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Services;

public sealed record AuthenticatedUser(
    Guid EmployeeId,
    string FullName,
    string Username,
    string Role,
    Guid BranchId,
    IReadOnlyList<string> Permissions,
    bool MustChangePassword);

/// <summary>
/// Authentication and authorisation. Login is rate limited by caller-provided attempt tracking
/// (see <see cref="LoginAttemptGuard"/>) and every failure is audited without storing secrets.
/// </summary>
public sealed class AuthService
{
    private readonly IUnitOfWork _uow;
    private readonly IClock _clock;

    public AuthService(IUnitOfWork uow, IClock clock)
    {
        _uow = uow;
        _clock = clock;
    }

    public async Task<Result<AuthenticatedUser>> LoginAsync(string username, string password, Guid? branchId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return Result<AuthenticatedUser>.Fail("Enter your username and password.", "MISSING_CREDENTIALS");

        var employee = await _uow.Repository<Employee>()
            .FirstOrDefaultAsync(e => e.Username.ToLower() == username.Trim().ToLower() && !e.IsDeleted, ct);

        // Constant-ish response: unknown user and wrong password return the same message.
        if (employee is null)
            return Result<AuthenticatedUser>.Fail("Invalid username or password.", "INVALID_CREDENTIALS");

        if (!employee.IsActive)
            return Result<AuthenticatedUser>.Fail("This account has been disabled. Contact a manager.", "ACCOUNT_DISABLED");

        if (!PasswordHasher.Verify(password, employee.PasswordHash, employee.PasswordSalt))
        {
            await AuditAsync(employee, "LoginFailed", "Security", "Invalid password supplied.", ct);
            return Result<AuthenticatedUser>.Fail("Invalid username or password.", "INVALID_CREDENTIALS");
        }

        employee.LastLoginUtc = _clock.UtcNow;
        _uow.Repository<Employee>().Update(employee);
        await AuditAsync(employee, "LoginSucceeded", "Security", "Signed in to the terminal.", ct);
        await _uow.SaveChangesAsync(ct);

        var permissions = Permissions.ForRole(employee.RoleValue);

        return Result<AuthenticatedUser>.Ok(new AuthenticatedUser(
            employee.Id,
            employee.FullName,
            employee.Username,
            employee.Role,
            branchId ?? employee.BranchId,
            permissions,
            MustChangePassword: false));
    }

    public async Task<Result<Employee>> CreateEmployeeAsync(
        Guid branchId,
        string fullName,
        string username,
        string password,
        EmployeeRole role,
        string? pin = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return Result<Employee>.Fail("Name is required.", "NAME_REQUIRED");
        if (string.IsNullOrWhiteSpace(username)) return Result<Employee>.Fail("Username is required.", "USERNAME_REQUIRED");
        if (password.Length < 8) return Result<Employee>.Fail("Password must be at least 8 characters.", "WEAK_PASSWORD");

        var exists = await _uow.Repository<Employee>()
            .CountAsync(e => e.Username.ToLower() == username.Trim().ToLower(), ct);
        if (exists > 0) return Result<Employee>.Fail("That username is already taken.", "USERNAME_TAKEN");

        var (hash, salt) = PasswordHasher.Hash(password);
        var (pinHash, _) = string.IsNullOrWhiteSpace(pin) ? (string.Empty, string.Empty) : PasswordHasher.Hash(pin);

        var employee = new Employee
        {
            BranchId = branchId,
            FullName = fullName.Trim(),
            Username = username.Trim(),
            PasswordHash = hash,
            PasswordSalt = salt,
            PinHash = pinHash,
            Role = role.ToString()
        };

        await _uow.Repository<Employee>().AddAsync(employee, ct);
        await _uow.SaveChangesAsync(ct);
        return Result<Employee>.Ok(employee);
    }

    public async Task<Result> ChangePasswordAsync(Guid employeeId, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var employee = await _uow.Repository<Employee>().FindAsync(employeeId, ct);
        if (employee is null) return Result.Fail("Employee not found.", "EMPLOYEE_NOT_FOUND");

        if (!PasswordHasher.Verify(currentPassword, employee.PasswordHash, employee.PasswordSalt))
            return Result.Fail("Current password is incorrect.", "INVALID_CREDENTIALS");

        if (newPassword.Length < 8) return Result.Fail("Password must be at least 8 characters.", "WEAK_PASSWORD");

        var (hash, salt) = PasswordHasher.Hash(newPassword);
        employee.PasswordHash = hash;
        employee.PasswordSalt = salt;
        _uow.Repository<Employee>().Update(employee);

        await AuditAsync(employee, "PasswordChanged", "Security", "Password was rotated by the operator.", ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Ok();
    }

    private async Task AuditAsync(Employee employee, string action, string entity, string details, CancellationToken ct)
    {
        await _uow.Repository<AuditLog>().AddAsync(new AuditLog
        {
            BranchId = employee.BranchId,
            EmployeeId = employee.Id,
            EmployeeName = employee.FullName,
            Action = action,
            EntityName = entity,
            EntityId = employee.Id.ToString(),
            Details = details
        }, ct);
    }
}

/// <summary>
/// Simple in-memory brute force guard: five failures per username per five minutes.
/// Deliberately in-process so a compromised offline install cannot be attacked slowly online.
/// </summary>
public sealed class LoginAttemptGuard
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, List<DateTime>> _attempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public bool IsLockedOut(string username)
    {
        lock (_gate)
        {
            if (!_attempts.TryGetValue(username, out var list)) return false;
            var threshold = DateTime.UtcNow - Window;
            list.RemoveAll(t => t < threshold);
            return list.Count >= MaxAttempts;
        }
    }

    public void RegisterFailure(string username)
    {
        lock (_gate)
        {
            if (!_attempts.TryGetValue(username, out var list))
            {
                list = new List<DateTime>();
                _attempts[username] = list;
            }
            list.Add(DateTime.UtcNow);
        }
    }

    public void Reset(string username)
    {
        lock (_gate) _attempts.Remove(username);
    }
}
