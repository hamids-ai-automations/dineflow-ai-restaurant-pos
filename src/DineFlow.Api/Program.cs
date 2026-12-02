using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using DineFlow.AI.Abstractions;
using DineFlow.Api;
using DineFlow.Api.Contracts;
using DineFlow.Application.Abstractions;
using DineFlow.Application.Receipts;
using DineFlow.Application.Security;
using DineFlow.Application.Services;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using DineFlow.Infrastructure.DependencyInjection;
using DineFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    var dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DineFlow");
    Directory.CreateDirectory(dataDirectory);
    builder.Configuration["ConnectionStrings:Default"] =
        $"Data Source={Path.Combine(dataDirectory, "dineflow.db")}";
}


builder.Services.AddDineFlow(builder.Configuration);

// The API is multi-tenant per request, so the ambient operator context has to be scoped
// (the desktop shells keep the default singleton registration).
builder.Services.AddScoped<IUserContext, UserContext>();

var jwtKey = builder.Configuration["Jwt:Key"] ?? Environment.GetEnvironmentVariable("DINEFLOW_JWT_KEY");
var jwtMinutes = int.TryParse(builder.Configuration["Jwt:Minutes"], out var parsedMinutes) ? parsedMinutes : 480;
var jwtOptions = new JwtOptions(jwtKey, jwtMinutes);
builder.Services.AddSingleton(jwtOptions);

var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = JwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = JwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

app.UseAuthentication();

// Push the authenticated operator into the request-scoped ambient context so the
// application services see the same permissions the token carries. This must run
// after UseAuthentication(): before it, HttpContext.User is still anonymous.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        var employeeId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var branchId = context.User.FindFirstValue("branch");
        var name = context.User.FindFirstValue(ClaimTypes.Name);
        var role = context.User.FindFirstValue(ClaimTypes.Role);
        var permissions = context.User.FindAll("perm").Select(c => c.Value).ToArray();

        if (Guid.TryParse(employeeId, out var employee) && Guid.TryParse(branchId, out var branch))
            context.RequestServices.GetRequiredService<IUserContext>()
                .SignIn(employee, name ?? "API", branch, role ?? "Waiter", permissions);
    }

    await next();
});

app.UseAuthorization();

await DatabaseInitializer.InitializeAsync(app.Services);

app.MapGet("/", () => Results.Ok(new { service = "DineFlow API", version = "1.0.0" }));

// ---------------------------------------------------------------- auth
app.MapPost("/api/auth/login", async (LoginRequest request, AuthService auth, JwtOptions jwt, CancellationToken ct) =>
{
    var result = await auth.LoginAsync(request.Username, request.Password, request.BranchId, ct);
    if (!result.Succeeded || result.Value is null)
        return Results.Unauthorized();

    var user = result.Value;
    var token = JwtTokens.Create(user, jwt);

    return Results.Ok(new LoginResponse(
        token.Token,
        token.ExpiresUtc,
        user.EmployeeId,
        user.FullName,
        user.Username,
        user.Role,
        user.BranchId,
        user.Permissions));
}).AllowAnonymous();

app.MapGet("/api/auth/me", (ClaimsPrincipal principal) => Results.Ok(new
{
    employeeId = principal.FindFirstValue(ClaimTypes.NameIdentifier),
    name = principal.FindFirstValue(ClaimTypes.Name),
    role = principal.FindFirstValue(ClaimTypes.Role),
    branchId = principal.FindFirstValue("branch"),
    permissions = principal.FindAll("perm").Select(c => c.Value)
})).RequireAuthorization();

// ---------------------------------------------------------------- menu
app.MapGet("/api/menu", async (IUnitOfWork uow, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        var menu = await uow.Menu.GetFullMenuAsync(branchId, ct);
        return Results.Ok(menu
            .GroupBy(i => i.Category?.Name ?? "Uncategorised")
            .OrderBy(g => g.Min(i => i.SortOrder))
            .Select(g => new
            {
                category = g.Key,
                items = g.Select(i => new
                {
                    i.Id,
                    i.Name,
                    i.Price,
                    i.IsTaxInclusive,
                    i.TaxRatePercent,
                    i.KitchenSection,
                    i.IsAvailable
                })
            }));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

// ---------------------------------------------------------------- orders
app.MapGet("/api/orders/open", async (IUnitOfWork uow, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        var orders = await uow.Orders.GetOpenOrdersAsync(branchId, ct);
        return Results.Ok(orders.Select(o => new
        {
            o.Id,
            o.OrderNumber,
            Type = o.Type.ToString(),
            Status = o.Status.ToString(),
            o.TableName,
            o.CustomerName,
            o.GuestCount,
            o.GrandTotal,
            o.OpenedUtc
        }));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapGet("/api/orders/{id:guid}", async (Guid id, IUnitOfWork uow, CancellationToken ct) =>
    {
        var order = await uow.Orders.GetWithDetailsAsync(id, ct);
        return order is null ? Results.NotFound() : Results.Ok(order.ToDetail());
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapPost("/api/orders", async (CreateOrderRequest request, OrderService orders, IUserContext session, CancellationToken ct) =>
    {
        if (session.EmployeeId is not { } employeeId || session.BranchId is not { } branchId)
            return Results.Forbid();

        if (!Enum.TryParse<OrderType>(request.Type, true, out var type))
            return Results.BadRequest(new { error = $"Unknown order type '{request.Type}'." });

        var result = await orders.CreateOrderAsync(
            branchId, type, request.TableId, employeeId, session.EmployeeName ?? "API",
            request.GuestCount, request.CustomerName, null, ct);

        return result.Succeeded
            ? Results.Created($"/api/orders/{result.Value!.Id}", new { orderId = result.Value.Id, result.Value.OrderNumber })
            : Results.BadRequest(new { error = result.Error, result.ErrorCode });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapPost("/api/orders/{id:guid}/lines", async (Guid id, AddLineRequest request, OrderService orders, CancellationToken ct) =>
    {
        var result = await orders.AddLineAsync(id, request.MenuItemId, request.Quantity,
            request.VariantName,
            request.Modifiers?.Select(m => (m.Name, m.PriceDelta)).ToList(),
            request.Notes, ct);

        return result.Succeeded
            ? Results.Ok(new
            {
                orderId = result.Value!.Id,
                result.Value.SubTotal,
                result.Value.DiscountTotal,
                result.Value.TaxTotal,
                result.Value.GrandTotal,
                lines = result.Value.Lines.Count
            })
            : Results.BadRequest(new { error = result.Error, result.ErrorCode });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapPatch("/api/orders/{id:guid}/lines/{lineId:guid}", async (Guid id, Guid lineId, SetQuantityRequest request, OrderService orders, CancellationToken ct) =>
    {
        var result = await orders.SetLineQuantityAsync(id, lineId, request.Quantity, ct);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapDelete("/api/orders/{id:guid}/lines/{lineId:guid}", async (Guid id, Guid lineId, string? reason, OrderService orders, CancellationToken ct) =>
    {
        var result = await orders.VoidLineAsync(id, lineId, reason ?? "Voided from API", ct);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosVoidOrder);

app.MapPost("/api/orders/{id:guid}/discount", async (Guid id, ApplyDiscountRequest request, OrderService orders, IUserContext session, CancellationToken ct) =>
    {
        if (!Enum.TryParse<DiscountType>(request.Type, true, out var type))
            return Results.BadRequest(new { error = $"Unknown discount type '{request.Type}'." });

        var canApprove = session.HasPermission(Permissions.PosApproveLargeDiscount);
        var result = await orders.ApplyDiscountAsync(
            id, type, request.Value, request.Reason,
            canApprove ? session.EmployeeName : null, canApprove, ct);

        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error, result.ErrorCode });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosApplyDiscount);

app.MapPost("/api/orders/{id:guid}/send-to-kitchen", async (Guid id, OrderService orders, CancellationToken ct) =>
    {
        var result = await orders.SendToKitchenAsync(id, ct);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapPost("/api/orders/{id:guid}/payments", async (Guid id, PaymentRequest request, OrderService orders, IUserContext session, CancellationToken ct) =>
    {
        if (!Enum.TryParse<PaymentMethod>(request.Method, true, out var method))
            return Results.BadRequest(new { error = $"Unknown payment method '{request.Method}'." });

        var result = await orders.AddPaymentAsync(id, method, request.Amount, request.Tendered,
            request.Reference, session.EmployeeId, session.EmployeeName, ct);

        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error, result.ErrorCode });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

app.MapPost("/api/orders/{id:guid}/complete", async (Guid id, OrderService orders, CancellationToken ct) =>
    {
        var result = await orders.CompleteAsync(id, ct: ct);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error, result.ErrorCode });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosCreateOrder);

// ---------------------------------------------------------------- kitchen
app.MapGet("/api/kitchen/queue", async (IUnitOfWork uow, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        var lines = await uow.Orders.GetKitchenQueueAsync(branchId, ct);
        // Kitchen tickets must keep their number/table even after the bill is settled,
        // so resolve against the whole trading day rather than open orders only.
        var todayOrders = await uow.Orders.GetOrdersForDayAsync(branchId, DateOnly.FromDateTime(DateTime.Now), ct);

        return Results.Ok(lines.Select(line =>
        {
            var order = todayOrders.FirstOrDefault(o => o.Id == line.OrderId);
            return new
            {
                lineId = line.Id,
                line.OrderId,
                orderNumber = order?.OrderNumber,
                table = order?.TableName,
                line.ItemName,
                line.VariantName,
                line.Quantity,
                line.Notes,
                line.KitchenSection,
                status = line.KitchenStatus.ToString(),
                line.QueuedUtc,
                line.StartedUtc,
                line.ReadyUtc
            };
        }));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.KitchenView);

app.MapPost("/api/kitchen/lines/{lineId:guid}/status", async (Guid lineId, KitchenStatusRequest request, OrderService orders, CancellationToken ct) =>
    {
        if (!Enum.TryParse<KitchenItemStatus>(request.Status, true, out var status))
            return Results.BadRequest(new { error = $"Unknown kitchen status '{request.Status}'." });

        var result = await orders.UpdateKitchenStatusAsync(lineId, status, ct);
        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.KitchenUpdateStatus);

// ---------------------------------------------------------------- reports / inventory / copilot
app.MapGet("/api/reports/dashboard", async (AnalyticsService analytics, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        return Results.Ok(await analytics.GetDashboardAsync(branchId, ct));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.ReportsView);

app.MapGet("/api/inventory/ingredients", async (IUnitOfWork uow, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        var items = await uow.Inventory.GetAllAsync(branchId, ct);
        return Results.Ok(items.Select(i => new
        {
            i.Id,
            i.Name,
            i.Unit,
            i.CurrentStock,
            i.MinimumStock,
            i.ReorderQuantity,
            i.CostPerUnit,
            i.IsActive
        }));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.InventoryView);

app.MapGet("/api/inventory/low-stock", async (InventoryService inventory, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        var items = await inventory.GetLowStockAsync(branchId, ct);
        return Results.Ok(items.Select(i => new
        {
            i.Id,
            i.Name,
            i.Unit,
            i.CurrentStock,
            i.MinimumStock,
            i.ReorderQuantity
        }));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.InventoryView);

app.MapPost("/api/inventory/{ingredientId:guid}/adjust", async (Guid ingredientId, AdjustStockRequest request, InventoryService inventory, IUserContext session, CancellationToken ct) =>
    {
        if (!Enum.TryParse<StockMovementType>(request.Type, true, out var type))
            return Results.BadRequest(new { error = $"Unknown movement type '{request.Type}'." });

        var result = await inventory.AdjustStockAsync(ingredientId, request.Delta, request.Reason,
            type, session.EmployeeId, ct);

        return result.Succeeded ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.InventoryAdjust);

app.MapPost("/api/copilot/ask", async (CopilotAskRequest request, IRestaurantCopilot copilot, IUserContext session, CancellationToken ct) =>
    {
        if (!session.HasPermission(Permissions.AiUse)) return Results.Forbid();
        if (session.BranchId is not { } branchId) return Results.Forbid();

        var answer = await copilot.AskAsync(new CopilotRequest(
            branchId, request.Question, session.EmployeeName, session.Role), ct);

        return Results.Ok(answer);
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.AiUse);

app.MapGet("/api/copilot/briefing", async (IRestaurantCopilot copilot, IUserContext session, CancellationToken ct) =>
    {
        if (session.BranchId is not { } branchId) return Results.Forbid();
        return Results.Ok(await copilot.GetDailyBriefingAsync(branchId, ct));
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.AiUse);

app.MapGet("/api/orders/{id:guid}/receipt", async (Guid id, HttpRequest request, ReceiptService receipts, CancellationToken ct) =>
    {
        var result = await receipts.BuildAsync(id, ct);
        if (!result.Succeeded)
            return Results.NotFound(new { error = result.Error, code = result.ErrorCode });

        var format = request.Query["format"].ToString();
        var text = string.Equals(format, "escpos", StringComparison.OrdinalIgnoreCase)
            ? result.Value!.ToEscPos()
            : result.Value!.ToPlainText();

        return Results.Text(text, "text/plain; charset=utf-8");
    })
    .RequireAuthorization()
    .RequirePermission(Permissions.PosReprintReceipt);

app.Run();