using System.Security.Cryptography;
using System.Text;
using DineFlow.Domain.Enums;

namespace DineFlow.Application.Security;

/// <summary>
/// Permission catalogue. Roles map to permission sets; every sensitive operation checks a
/// permission instead of testing role names, which keeps authorisation auditable.
/// </summary>
public static class Permissions
{
    // Point of sale
    public const string PosCreateOrder = "pos.order.create";
    public const string PosVoidOrder = "pos.order.void";
    public const string PosApplyDiscount = "pos.discount.apply";
    public const string PosApproveLargeDiscount = "pos.discount.approve";
    public const string PosRefund = "pos.refund";
    public const string PosReprintReceipt = "pos.receipt.reprint";

    // Kitchen
    public const string KitchenView = "kitchen.view";
    public const string KitchenUpdateStatus = "kitchen.status.update";

    // Inventory
    public const string InventoryView = "inventory.view";
    public const string InventoryAdjust = "inventory.adjust";
    public const string InventoryPurchase = "inventory.purchase";
    public const string InventoryManageItems = "inventory.items.manage";

    // Back office
    public const string MenuManage = "menu.manage";
    public const string EmployeeManage = "employee.manage";
    public const string ReportsView = "reports.view";
    public const string SettingsManage = "settings.manage";
    public const string CashSessionManage = "cash.session.manage";
    public const string AiUse = "ai.use";
    public const string AiApproveAction = "ai.action.approve";
    public const string CustomerManage = "customer.manage";

    /// <summary>Full permission catalogue, used by the settings screen.</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        PosCreateOrder, PosVoidOrder, PosApplyDiscount, PosApproveLargeDiscount, PosRefund,
        PosReprintReceipt, KitchenView, KitchenUpdateStatus, InventoryView, InventoryAdjust,
        InventoryPurchase, InventoryManageItems, MenuManage, EmployeeManage, ReportsView,
        SettingsManage, CashSessionManage, AiUse, AiApproveAction, CustomerManage
    };

    private static readonly Dictionary<EmployeeRole, string[]> Matrix = new()
    {
        [EmployeeRole.Administrator] = All.ToArray(),

        [EmployeeRole.Manager] = new[]
        {
            PosCreateOrder, PosVoidOrder, PosApplyDiscount, PosApproveLargeDiscount, PosRefund,
            PosReprintReceipt, KitchenView, KitchenUpdateStatus, InventoryView, InventoryAdjust,
            InventoryPurchase, InventoryManageItems, MenuManage, EmployeeManage, ReportsView,
            CashSessionManage, AiUse, AiApproveAction, CustomerManage
        },

        [EmployeeRole.Cashier] = new[]
        {
            PosCreateOrder, PosApplyDiscount, PosReprintReceipt, KitchenView, InventoryView,
            ReportsView, CashSessionManage, AiUse, CustomerManage
        },

        [EmployeeRole.Waiter] = new[]
        {
            PosCreateOrder, KitchenView, InventoryView, AiUse, CustomerManage
        },

        [EmployeeRole.Kitchen] = new[]
        {
            KitchenView, KitchenUpdateStatus, InventoryView
        }
    };

    public static IReadOnlyList<string> ForRole(EmployeeRole role) =>
        Matrix.TryGetValue(role, out var set) ? set : Array.Empty<string>();

    public static bool RoleHas(EmployeeRole role, string permission) =>
        Matrix.TryGetValue(role, out var set) && set.Contains(permission);

    /// <summary>Discounts above this percentage require an approval permission.</summary>
    public const decimal LargeDiscountThresholdPercent = 15m;

    /// <summary>Refunds above this amount require an approval permission.</summary>
    public const decimal LargeRefundThreshold = 5000m;
}

/// <summary>
/// PBKDF2-SHA256 password hashing with a per-user random salt.
/// 120,000 iterations keeps the cost acceptable for a till login while resisting offline attack.
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 120_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;

    public static (string Hash, string Salt) Hash(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, KeySize);

        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public static bool Verify(string password, string hashBase64, string saltBase64)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hashBase64) || string.IsNullOrEmpty(saltBase64))
            return false;

        try
        {
            var salt = Convert.FromBase64String(saltBase64);
            var expected = Convert.FromBase64String(hashBase64);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, expected.Length);

            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
