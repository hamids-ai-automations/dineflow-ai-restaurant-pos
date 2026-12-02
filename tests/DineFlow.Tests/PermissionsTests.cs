using DineFlow.Application.Security;
using DineFlow.Domain.Enums;
using Xunit;

namespace DineFlow.Tests;

/// <summary>
/// Authorisation is enforced through permissions, never role names, so these tests assert the role
/// matrix itself. A regression here would silently widen what a waiter or a kitchen account can do.
/// </summary>
public class PermissionsTests
{
    [Fact]
    public void Administrator_HasEveryPermissionInTheCatalogue()
    {
        var permissions = Permissions.ForRole(EmployeeRole.Administrator);

        Assert.Equal(Permissions.All.Count, permissions.Count);
        foreach (var permission in Permissions.All)
            Assert.Contains(permission, permissions);
    }

    [Fact]
    public void Kitchen_RoleCannotTakeMoney()
    {
        Assert.False(Permissions.RoleHas(EmployeeRole.Kitchen, Permissions.PosCreateOrder));
        Assert.False(Permissions.RoleHas(EmployeeRole.Kitchen, Permissions.PosRefund));
        Assert.False(Permissions.RoleHas(EmployeeRole.Kitchen, Permissions.PosApplyDiscount));
        Assert.True(Permissions.RoleHas(EmployeeRole.Kitchen, Permissions.KitchenUpdateStatus));
    }

    [Fact]
    public void Cashier_CanReprintReceiptsButCannotManageSettings()
    {
        Assert.True(Permissions.RoleHas(EmployeeRole.Cashier, Permissions.PosReprintReceipt));
        Assert.False(Permissions.RoleHas(EmployeeRole.Cashier, Permissions.SettingsManage));
        Assert.False(Permissions.RoleHas(EmployeeRole.Cashier, Permissions.EmployeeManage));
    }

    [Fact]
    public void Waiter_CannotVoidOrDiscount()
    {
        Assert.True(Permissions.RoleHas(EmployeeRole.Waiter, Permissions.PosCreateOrder));
        Assert.False(Permissions.RoleHas(EmployeeRole.Waiter, Permissions.PosVoidOrder));
        Assert.False(Permissions.RoleHas(EmployeeRole.Waiter, Permissions.PosApplyDiscount));
    }

    [Fact]
    public void Manager_CanApproveLargeDiscountsButNotChangeSettings()
    {
        Assert.True(Permissions.RoleHas(EmployeeRole.Manager, Permissions.PosApproveLargeDiscount));
        Assert.False(Permissions.RoleHas(EmployeeRole.Manager, Permissions.SettingsManage));
    }

    [Fact]
    public void PasswordHasher_RoundTripsAndRejectsWrongPassword()
    {
        var (hash, salt) = PasswordHasher.Hash("DineFlow@2026!");

        Assert.True(PasswordHasher.Verify("DineFlow@2026!", hash, salt));
        Assert.False(PasswordHasher.Verify("dineflow@2026!", hash, salt));
        Assert.False(PasswordHasher.Verify("DineFlow@2026!", hash, "not-base64"));
    }

    [Fact]
    public void PasswordHasher_UsesFreshSaltForEachHash()
    {
        var first = PasswordHasher.Hash("same-password");
        var second = PasswordHasher.Hash("same-password");

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
    }
}
