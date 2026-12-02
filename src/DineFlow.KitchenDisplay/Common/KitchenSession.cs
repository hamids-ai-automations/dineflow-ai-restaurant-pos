using DineFlow.Application.Abstractions;

namespace DineFlow.KitchenDisplay.Common;

/// <summary>Signed-in kitchen station. Written once at login so every board reads the same branch.</summary>
public static class KitchenSession
{
    public static Guid EmployeeId { get; private set; }
    public static string EmployeeName { get; private set; } = "Kitchen";
    public static string Role { get; private set; } = string.Empty;
    public static Guid BranchId { get; private set; }
    public static string BranchName { get; private set; } = "DineFlow";
    public static IReadOnlyList<string> Permissions { get; private set; } = Array.Empty<string>();

    public static void SignIn(IUserContext context, Guid employeeId, string employeeName, string role,
        Guid branchId, string branchName, IEnumerable<string> permissions)
    {
        EmployeeId = employeeId;
        EmployeeName = employeeName;
        Role = role;
        BranchId = branchId;
        BranchName = branchName;
        Permissions = permissions.ToList();
        context.SignIn(employeeId, employeeName, branchId, role, Permissions);
    }

    public static bool Can(string permission) =>
        Permissions.Contains(permission, StringComparer.OrdinalIgnoreCase);
}
