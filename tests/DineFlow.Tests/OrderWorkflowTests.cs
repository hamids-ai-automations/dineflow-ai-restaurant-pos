using DineFlow.Application.Abstractions;
using DineFlow.Application.Receipts;
using DineFlow.Application.Services;
using DineFlow.Domain.Enums;
using DineFlow.Infrastructure.Persistence;
using DineFlow.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DineFlow.Tests;

/// <summary>
/// End to end workflow against a real SQLite database created from the EF model and filled by the
/// production seeder. This is the test that proves the shipped stack (schema + seed + services)
/// actually opens a ticket, cooks it, takes payment and prints a receipt.
/// </summary>
public sealed class OrderWorkflowTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private DineFlowDbContext _db = null!;
    private UnitOfWork _uow = null!;
    private readonly IClock _clock = new SystemClock();

    /// <summary>Mirrors what DatabaseSeeder uses, including the environment override.</summary>
    private static string SeedPassword =>
        Environment.GetEnvironmentVariable("DINEFLOW_SEED_PASSWORD") is { Length: > 0 } value
            ? value
            : "DineFlow@2026!";

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<DineFlowDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new DineFlowDbContext(options);
        await _db.Database.EnsureCreatedAsync();
        await DatabaseSeeder.SeedAsync(_db);

        _uow = new UnitOfWork(_db);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Login_WithSeededAdministrator_SucceedsWithTwentyPermissions()
    {
        var auth = new AuthService(_uow, _clock);

        var result = await auth.LoginAsync(DatabaseSeeder.DemoUsername, SeedPassword);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("admin", result.Value!.Username);
        Assert.Equal(20, result.Value.Permissions.Count);
        Assert.Contains(Application.Security.Permissions.PosCreateOrder, result.Value.Permissions);
    }

    [Fact]
    public async Task Login_WithWrongPassword_Fails()
    {
        var auth = new AuthService(_uow, _clock);

        var result = await auth.LoginAsync(DatabaseSeeder.DemoUsername, "wrong-password");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task FullTicketLifecycle_PricesSendsToKitchenPaysAndPrintsReceipt()
    {
        var admin = await _db.Employees.FirstAsync(e => e.Username == "admin");
        var menuItem = await _db.MenuItems.FirstAsync(m => m.IsActive);
        var orders = new OrderService(_uow, _clock);

        var created = await orders.CreateOrderAsync(
            admin.BranchId, OrderType.Takeaway, null, admin.Id, admin.FullName, guestCount: 1);
        Assert.True(created.Succeeded, created.Error);

        var orderId = created.Value!.Id;

        var added = await orders.AddLineAsync(orderId, menuItem.Id, quantity: 2m);
        Assert.True(added.Succeeded, added.Error);

        var order = await _uow.Orders.GetWithDetailsAsync(orderId);
        Assert.NotNull(order);
        Assert.Single(order!.Lines);
        Assert.True(order.GrandTotal > 0m);
        Assert.Equal(2m, order.Lines[0].Quantity);

        var sent = await orders.SendToKitchenAsync(orderId);
        Assert.True(sent.Succeeded, sent.Error);

        order = await _uow.Orders.GetWithDetailsAsync(orderId);
        Assert.All(order!.Lines, l => Assert.NotEqual(KitchenItemStatus.NotSent, l.KitchenStatus));

        var paid = await orders.AddPaymentAsync(
            orderId, PaymentMethod.Cash, order.GrandTotal, tendered: order.GrandTotal + 100m);
        Assert.True(paid.Succeeded, paid.Error);

        var completed = await orders.CompleteAsync(orderId);
        Assert.True(completed.Succeeded, completed.Error);

        var closed = await _uow.Orders.GetWithDetailsAsync(orderId);
        Assert.Equal(OrderStatus.Completed, closed!.Status);
        Assert.Equal(closed.GrandTotal, closed.PaidTotal);

        var receipt = await new ReceiptService(_uow).BuildAsync(orderId);
        Assert.True(receipt.Succeeded, receipt.Error);

        var document = receipt.Value!;
        Assert.Equal(closed.OrderNumber, document.OrderNumber);
        Assert.Single(document.Lines);
        Assert.NotEmpty(document.Payments);
        Assert.Equal(0m, document.BalanceDue);
        Assert.Contains(document.OrderNumber, document.ToPlainText());
    }

    [Fact]
    public async Task ReceiptService_UnknownOrder_ReturnsFailureInsteadOfThrowing()
    {
        var result = await new ReceiptService(_uow).BuildAsync(Guid.NewGuid());

        Assert.False(result.Succeeded);
        Assert.Equal("ORDER_NOT_FOUND", result.ErrorCode);
    }

    [Fact]
    public async Task Seeder_IsIdempotent()
    {
        var branchesBefore = await _db.Branches.CountAsync();

        await DatabaseSeeder.SeedAsync(_db);

        Assert.Equal(branchesBefore, await _db.Branches.CountAsync());
    }
}
