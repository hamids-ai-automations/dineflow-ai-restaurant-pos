using DineFlow.Application.Abstractions;

namespace DineFlow.Desktop.Common;

/// <summary>
/// Session state for the signed-in operator. The shell writes it once after login and every view
/// reads from here, so no view can silently act as a different user.
/// </summary>
public static class AppSession
{
    public static Guid EmployeeId { get; private set; }
    public static string EmployeeName { get; private set; } = "Guest";
    public static string Role { get; private set; } = string.Empty;
    public static Guid BranchId { get; private set; }
    public static string BranchName { get; private set; } = "DineFlow";
    public static string CurrencySymbol { get; private set; } = "Rs";
    public static IReadOnlyList<string> Permissions { get; private set; } = Array.Empty<string>();

    public static void SignIn(IUserContext context, Guid employeeId, string employeeName, string role, Guid branchId,
        string branchName, IEnumerable<string> permissions, string currencySymbol = "Rs")
    {
        EmployeeId = employeeId;
        EmployeeName = employeeName;
        Role = role;
        BranchId = branchId;
        BranchName = branchName;
        CurrencySymbol = string.IsNullOrWhiteSpace(currencySymbol) ? "Rs" : currencySymbol;
        Permissions = permissions.ToList();

        // Keep the ambient context in sync: services check permissions through it, not through the UI.
        context.SignIn(employeeId, employeeName, branchId, role, Permissions);
    }

    public static bool Can(string permission) =>
        Permissions.Contains(permission, StringComparer.OrdinalIgnoreCase);
}
