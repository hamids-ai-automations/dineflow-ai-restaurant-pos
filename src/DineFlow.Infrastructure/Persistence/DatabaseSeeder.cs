using DineFlow.Application.Security;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DineFlow.Infrastructure.Persistence;

/// <summary>
/// Creates a realistic demo restaurant the first time the database is created, so that the POS,
/// the kitchen display and the AI copilot all have data to work with on a fresh install.
///
/// The seed is idempotent: if a branch already exists nothing is touched. Credentials come from
/// the environment (DINEFLOW_SEED_PASSWORD) and MUST be changed before any real deployment.
/// </summary>
public static class DatabaseSeeder
{
    public const string DemoUsername = "admin";
    private const string DefaultPassword = "DineFlow@2026!";

    public static async Task SeedAsync(DineFlowDbContext db, CancellationToken ct = default)
    {
        if (await db.Branches.AnyAsync(ct)) return;

        var password = Environment.GetEnvironmentVariable("DINEFLOW_SEED_PASSWORD");
        if (string.IsNullOrWhiteSpace(password)) password = DefaultPassword;

        var tenant = new Tenant
        {
            Name = "Hamid Restaurant Group",
            ContactEmail = "owner@dineflow.local",
            Plan = "Standard"
        };
        db.Tenants.Add(tenant);

        var branch = new Branch
        {
            TenantId = tenant.Id,
            Name = "DineFlow Lahore",
            Code = "LHR-01",
            Address = "Gulberg III, Lahore, Pakistan",
            Phone = "+92 300 0000000",
            CurrencyCode = "PKR",
            CurrencySymbol = "Rs",
            TimeZoneId = "Asia/Karachi",
            ServiceChargePercent = 0m
        };
        db.Branches.Add(branch);
        var branchId = branch.Id;

        // ---------- Floor plan ----------
        var hall = new Zone { BranchId = branchId, Name = "Main Hall", ColorHex = "#2DD4BF", SortOrder = 1 };
        var terrace = new Zone { BranchId = branchId, Name = "Terrace", ColorHex = "#F59E0B", SortOrder = 2 };
        db.Zones.AddRange(hall, terrace);

        var tables = new List<RestaurantTable>();
        for (var i = 1; i <= 8; i++)
            tables.Add(new RestaurantTable
            {
                BranchId = branchId, ZoneId = hall.Id, Name = $"H{i}", Seats = i <= 4 ? 2 : 4,
                PosX = 60 + (i % 4) * 130, PosY = 60 + (i / 4) * 140
            });
        for (var i = 1; i <= 4; i++)
            tables.Add(new RestaurantTable
            {
                BranchId = branchId, ZoneId = terrace.Id, Name = $"T{i}", Seats = 4,
                PosX = 70 + (i - 1) * 150, PosY = 80, Shape = "Round"
            });
        db.Tables.AddRange(tables);

        // ---------- Tax ----------
        var gst = new TaxRate { BranchId = branchId, Name = "GST 16%", RatePercent = 16m, IsInclusive = false, IsDefault = true };
        db.TaxRates.Add(gst);

        // ---------- Menu ----------
        var cats = new Dictionary<string, Category>
        {
            ["Starters"] = new() { BranchId = branchId, Name = "Starters", ColorHex = "#38BDF8", SortOrder = 1, IconGlyph = "\uE7C1" },
            ["Mains"] = new() { BranchId = branchId, Name = "Mains", ColorHex = "#F97316", SortOrder = 2, IconGlyph = "\uE7C2" },
            ["Grill"] = new() { BranchId = branchId, Name = "Grill", ColorHex = "#EF4444", SortOrder = 3, IconGlyph = "\uE7C3" },
            ["Pizza"] = new() { BranchId = branchId, Name = "Pizza", ColorHex = "#A855F7", SortOrder = 4, IconGlyph = "\uE7C4" },
            ["Desserts"] = new() { BranchId = branchId, Name = "Desserts", ColorHex = "#EC4899", SortOrder = 5, IconGlyph = "\uE7C5" },
            ["Drinks"] = new() { BranchId = branchId, Name = "Drinks", ColorHex = "#22C55E", SortOrder = 6, IconGlyph = "\uE7C6" }
        };
        db.Categories.AddRange(cats.Values);

        // ---------- Ingredients ----------
        var ingredients = new List<Ingredient>
        {
            NewIngredient(branchId, "Beef Mince", "ING-001", "kg", 8.5m, 24m, 8m),
            NewIngredient(branchId, "Chicken Breast", "ING-002", "kg", 6.2m, 18m, 6m),
            NewIngredient(branchId, "Burger Bun", "ING-003", "pc", 0.25m, 120m, 40m),
            NewIngredient(branchId, "Pizza Dough", "ING-004", "pc", 0.9m, 60m, 20m),
            NewIngredient(branchId, "Mozzarella", "ING-005", "kg", 12m, 8.5m, 4m),
            NewIngredient(branchId, "Tomato", "ING-006", "kg", 1.2m, 15m, 5m),
            NewIngredient(branchId, "Lettuce", "ING-007", "kg", 1.5m, 3.5m, 3m),
            NewIngredient(branchId, "Onion", "ING-008", "kg", 0.9m, 20m, 6m),
            NewIngredient(branchId, "Potato", "ING-009", "kg", 0.75m, 30m, 10m),
            NewIngredient(branchId, "Cooking Oil", "ING-010", "L", 3.5m, 12m, 5m),
            NewIngredient(branchId, "Flour", "ING-011", "kg", 1.1m, 40m, 15m),
            NewIngredient(branchId, "Dark Chocolate", "ING-012", "kg", 14m, 4.6m, 2m),
            NewIngredient(branchId, "Milk", "ING-013", "L", 1.3m, 20m, 8m),
            NewIngredient(branchId, "Coffee Beans", "ING-014", "kg", 22m, 2.4m, 1.5m),
            NewIngredient(branchId, "Soft Drink Syrup", "ING-015", "L", 4m, 8m, 3m),
            NewIngredient(branchId, "Mushroom", "ING-016", "kg", 5m, 3.6m, 2m)
        };
        db.Ingredients.AddRange(ingredients);
        var ing = ingredients.ToDictionary(i => i.Name);

        var items = new List<MenuItem>
        {
            NewItem(branchId, cats["Starters"], gst, "Loaded Fries", "FD-001", 650m, 210m, "Fryer", 8, 1,
                ("Potato", 0.25m, "kg"), ("Mozzarella", 0.05m, "kg"), ("Cooking Oil", 0.04m, "L")),
            NewItem(branchId, cats["Starters"], gst, "Chicken Wings", "FD-002", 890m, 320m, "Fryer", 12, 2,
                ("Chicken Breast", 0.3m, "kg"), ("Cooking Oil", 0.05m, "L"), ("Flour", 0.05m, "kg")),
            NewItem(branchId, cats["Starters"], gst, "Mozzarella Sticks", "FD-003", 720m, 260m, "Fryer", 9, 3,
                ("Mozzarella", 0.12m, "kg"), ("Flour", 0.06m, "kg"), ("Cooking Oil", 0.04m, "L")),

            NewItem(branchId, cats["Mains"], gst, "Beef Burger", "MN-001", 1250m, 470m, "Grill", 14, 10,
                ("Burger Bun", 1m, "pc"), ("Beef Mince", 0.18m, "kg"), ("Mozzarella", 0.03m, "kg"),
                ("Lettuce", 0.03m, "kg"), ("Tomato", 0.03m, "kg"), ("Onion", 0.02m, "kg")),
            NewItem(branchId, cats["Mains"], gst, "Chicken Burger", "MN-002", 1100m, 390m, "Grill", 13, 11,
                ("Burger Bun", 1m, "pc"), ("Chicken Breast", 0.16m, "kg"), ("Lettuce", 0.03m, "kg"), ("Tomato", 0.02m, "kg")),
            NewItem(branchId, cats["Mains"], gst, "Alfredo Pasta", "MN-003", 1350m, 420m, "Kitchen", 16, 12,
                ("Flour", 0.08m, "kg"), ("Milk", 0.2m, "L"), ("Mozzarella", 0.06m, "kg"), ("Mushroom", 0.05m, "kg")),
            NewItem(branchId, cats["Mains"], gst, "Chicken Biryani", "MN-004", 950m, 300m, "Kitchen", 18, 13,
                ("Chicken Breast", 0.22m, "kg"), ("Onion", 0.06m, "kg"), ("Cooking Oil", 0.03m, "L")),

            NewItem(branchId, cats["Grill"], gst, "Chicken Tikka", "GR-001", 1150m, 380m, "Grill", 20, 20,
                ("Chicken Breast", 0.32m, "kg"), ("Cooking Oil", 0.02m, "L"), ("Onion", 0.04m, "kg")),
            NewItem(branchId, cats["Grill"], gst, "Seekh Kebab", "GR-002", 1250m, 420m, "Grill", 18, 21,
                ("Beef Mince", 0.25m, "kg"), ("Onion", 0.05m, "kg")),
            NewItem(branchId, cats["Grill"], gst, "Ribeye Steak", "GR-003", 2400m, 900m, "Grill", 25, 22,
                ("Beef Mince", 0.35m, "kg"), ("Cooking Oil", 0.03m, "L")),

            NewItem(branchId, cats["Pizza"], gst, "Margherita Pizza", "PZ-001", 1200m, 330m, "Pizza", 15, 30,
                ("Pizza Dough", 1m, "pc"), ("Mozzarella", 0.12m, "kg"), ("Tomato", 0.08m, "kg")),
            NewItem(branchId, cats["Pizza"], gst, "Chicken Fajita Pizza", "PZ-002", 1800m, 560m, "Pizza", 17, 31,
                ("Pizza Dough", 1m, "pc"), ("Mozzarella", 0.15m, "kg"), ("Chicken Breast", 0.15m, "kg"), ("Onion", 0.04m, "kg")),
            NewItem(branchId, cats["Pizza"], gst, "Pepperoni Pizza", "PZ-003", 1900m, 620m, "Pizza", 17, 32,
                ("Pizza Dough", 1m, "pc"), ("Mozzarella", 0.14m, "kg"), ("Beef Mince", 0.12m, "kg"), ("Tomato", 0.06m, "kg")),

            NewItem(branchId, cats["Desserts"], gst, "Chocolate Lava Cake", "DS-001", 650m, 180m, "Desserts", 8, 40,
                ("Dark Chocolate", 0.06m, "kg"), ("Flour", 0.05m, "kg"), ("Milk", 0.08m, "L")),
            NewItem(branchId, cats["Desserts"], gst, "New York Cheesecake", "DS-002", 700m, 210m, "Desserts", 5, 41,
                ("Mozzarella", 0.08m, "kg"), ("Flour", 0.04m, "kg"), ("Milk", 0.1m, "L")),

            NewItem(branchId, cats["Drinks"], gst, "Soft Drink", "DR-001", 250m, 60m, "Bar", 2, 50,
                ("Soft Drink Syrup", 0.06m, "L")),
            NewItem(branchId, cats["Drinks"], gst, "Cappuccino", "DR-002", 450m, 110m, "Bar", 4, 51,
                ("Coffee Beans", 0.018m, "kg"), ("Milk", 0.15m, "L")),
            NewItem(branchId, cats["Drinks"], gst, "Mint Lemonade", "DR-003", 380m, 90m, "Bar", 4, 52,
                ("Onion", 0.01m, "kg"), ("Soft Drink Syrup", 0.03m, "L"))
        };
        db.MenuItems.AddRange(items);

        var variants = new List<MenuItemVariant>();
        foreach (var item in items.Where(i => i.CategoryId == cats["Pizza"].Id || i.CategoryId == cats["Drinks"].Id))
        {
            variants.Add(new MenuItemVariant { MenuItemId = item.Id, Name = "Regular", PriceDelta = 0m, IsDefault = true });
            variants.Add(new MenuItemVariant { MenuItemId = item.Id, Name = "Large", PriceDelta = 350m });
        }
        db.MenuItemVariants.AddRange(variants);

        var recipeLines = items
            .SelectMany(i => i.Recipe)
            .ToList();

        // Recipes are authored by ingredient name for readability; resolve the foreign keys now.
        foreach (var line in recipeLines)
            if (ing.TryGetValue(line.IngredientName, out var ingredient))
                line.IngredientId = ingredient.Id;

        db.RecipeLines.AddRange(recipeLines);

        // ---------- Modifier groups ----------
        var extras = new ModifierGroup { BranchId = branchId, Name = "Extras", MinSelection = 0, MaxSelection = 4 };
        var spice = new ModifierGroup { BranchId = branchId, Name = "Spice level", MinSelection = 1, MaxSelection = 1, IsRequired = true };
        db.ModifierGroups.AddRange(extras, spice);
        db.ModifierOptions.AddRange(
            new ModifierOption { ModifierGroupId = extras.Id, Name = "Extra Cheese", PriceDelta = 120m },
            new ModifierOption { ModifierGroupId = extras.Id, Name = "Extra Patty", PriceDelta = 250m },
            new ModifierOption { ModifierGroupId = extras.Id, Name = "Bacon", PriceDelta = 180m },
            new ModifierOption { ModifierGroupId = spice.Id, Name = "Mild", PriceDelta = 0m },
            new ModifierOption { ModifierGroupId = spice.Id, Name = "Medium", PriceDelta = 0m },
            new ModifierOption { ModifierGroupId = spice.Id, Name = "Hot", PriceDelta = 0m });

        // ---------- Suppliers ----------
        var supplier = new Supplier
        {
            BranchId = branchId, Name = "Metro Cash & Carry", ContactName = "Imran Sheikh",
            Phone = "+92 42 111 222 333", Email = "orders@metro.local", PaymentTermsDays = 15
        };
        var bakery = new Supplier
        {
            BranchId = branchId, Name = "Lahore Fresh Bakery", ContactName = "Nadeem Butt",
            Phone = "+92 42 333 444 555", PaymentTermsDays = 7
        };
        db.Suppliers.AddRange(supplier, bakery);

        // ---------- Staff ----------
        var employees = new List<Employee>
        {
            NewEmployee(branchId, "Hamid Raza", "admin", EmployeeRole.Administrator, password, 9000m, "2468"),
            NewEmployee(branchId, "Sara Khan", "manager", EmployeeRole.Manager, password, 6500m, "1357"),
            NewEmployee(branchId, "Ali Ahmed", "cashier", EmployeeRole.Cashier, password, 4200m, "1122"),
            NewEmployee(branchId, "Bilal Hussain", "waiter", EmployeeRole.Waiter, password, 3500m, "3344"),
            NewEmployee(branchId, "Omar Farooq", "kitchen", EmployeeRole.Kitchen, password, 3800m, "5566")
        };
        db.Employees.AddRange(employees);
        var admin = employees[0];
        var cashier = employees[2];
        var waiter = employees[3];

        // ---------- Settings ----------
        db.BranchSettings.AddRange(
            new BranchSetting { BranchId = branchId, Key = "receipt.footer", Value = "Thank you for dining with DineFlow AI" },
            new BranchSetting { BranchId = branchId, Key = "pos.rounding", Value = "nearest-1" },
            new BranchSetting { BranchId = branchId, Key = "kitchen.sla.minutes", Value = "15" },
            new BranchSetting { BranchId = branchId, Key = "loyalty.pointsPerCurrency", Value = "0.01" });

        // ---------- Customers ----------
        var customers = new List<Customer>
        {
            new() { BranchId = branchId, FullName = "Ayesha Malik", Phone = "+92 301 1111111", LoyaltyPoints = 420, Tier = LoyaltyTier.Silver, LifetimeSpend = 42000m, VisitCount = 18, MarketingConsent = true },
            new() { BranchId = branchId, FullName = "Usman Tariq", Phone = "+92 302 2222222", LoyaltyPoints = 95, Tier = LoyaltyTier.Bronze, LifetimeSpend = 9500m, VisitCount = 5 },
            new() { BranchId = branchId, FullName = "Hina Shah", Phone = "+92 303 3333333", LoyaltyPoints = 1180, Tier = LoyaltyTier.Gold, LifetimeSpend = 118000m, VisitCount = 44, MarketingConsent = true }
        };
        db.Customers.AddRange(customers);

        // ---------- Historical trading data (21 days) ----------
        var rnd = new Random(20260412);
        var orders = new List<Order>();
        var orderLines = new List<OrderLine>();
        var payments = new List<Payment>();
        var movements = new List<StockMovement>();
        var now = DateTime.Now;

        for (var dayOffset = 21; dayOffset >= 0; dayOffset--)
        {
            var day = now.Date.AddDays(-dayOffset);
            var isWeekend = day.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday;
            var orderCount = dayOffset == 0
                ? 8
                : rnd.Next(isWeekend ? 11 : 7, isWeekend ? 17 : 12);

            var sequence = 0;
            for (var n = 0; n < orderCount; n++)
            {
                sequence++;
                var isLunch = rnd.NextDouble() < 0.4;
                var hour = isLunch ? rnd.Next(12, 16) : rnd.Next(19, 23);
                var openedLocal = day.AddHours(hour).AddMinutes(rnd.Next(0, 59));
                var openedUtc = TimeZoneInfo.ConvertTimeToUtc(openedLocal, TimeZoneInfo.Local);

                var isOpenBill = dayOffset == 0 && n >= orderCount - 3;
                var table = tables[rnd.Next(tables.Count)];
                var order = new Order
                {
                    BranchId = branchId,
                    OrderNumber = $"{day:yyyyMMdd}-{sequence:0000}",
                    DailySequence = sequence,
                    Type = rnd.NextDouble() < 0.75 ? OrderType.DineIn : OrderType.Takeaway,
                    Status = isOpenBill ? OrderStatus.SentToKitchen : OrderStatus.Completed,
                    TableId = isOpenBill ? table.Id : null,
                    TableName = isOpenBill ? table.Name : null,
                    EmployeeId = rnd.NextDouble() < 0.6 ? waiter.Id : cashier.Id,
                    EmployeeName = rnd.NextDouble() < 0.6 ? waiter.FullName : cashier.FullName,
                    GuestCount = rnd.Next(1, 5),
                    OpenedUtc = openedUtc,
                    SentToKitchenUtc = openedUtc.AddMinutes(2),
                    ClosedUtc = isOpenBill ? null : openedUtc.AddMinutes(rnd.Next(35, 80)),
                    CreatedUtc = openedUtc,
                    UpdatedUtc = openedUtc
                };

                if (isOpenBill) table.Status = TableStatus.Occupied;

                decimal subTotal = 0m, taxTotal = 0m;
                var lineCount = rnd.Next(1, 5);
                var chosen = items.OrderBy(_ => rnd.Next()).Take(lineCount).ToList();

                foreach (var item in chosen)
                {
                    var qty = rnd.Next(1, 3);
                    var lineGross = item.Price * qty;
                    var lineTax = Round(lineGross * item.TaxRatePercent / 100m);

                    var line = new OrderLine
                    {
                        OrderId = order.Id,
                        MenuItemId = item.Id,
                        ItemName = item.Name,
                        CategoryName = cats.FirstOrDefault(c => c.Value.Id == item.CategoryId).Key,
                        UnitPrice = item.Price,
                        Quantity = qty,
                        TaxRatePercent = item.TaxRatePercent,
                        IsTaxInclusive = item.IsTaxInclusive,
                        TaxAmount = lineTax,
                        LineTotal = Round(lineGross),
                        KitchenSection = item.KitchenSection,
                        PrepMinutes = item.PrepMinutes,
                        KitchenStatus = isOpenBill ? KitchenItemStatus.Queued : KitchenItemStatus.Served,
                        QueuedUtc = openedUtc.AddMinutes(2),
                        StartedUtc = isOpenBill ? null : openedUtc.AddMinutes(4),
                        ReadyUtc = isOpenBill ? null : openedUtc.AddMinutes(4 + item.PrepMinutes),
                        CreatedUtc = openedUtc
                    };

                    orderLines.Add(line);
                    subTotal += lineGross;
                    taxTotal += lineTax;
                }

                order.SubTotal = Round(subTotal);
                order.TaxTotal = Round(taxTotal);
                order.GrandTotal = Round(subTotal + taxTotal);
                order.PaidTotal = isOpenBill ? 0m : order.GrandTotal;

                if (!isOpenBill)
                {
                    var useCash = rnd.NextDouble() < 0.55;
                    payments.Add(new Payment
                    {
                        OrderId = order.Id,
                        Method = useCash ? PaymentMethod.Cash : PaymentMethod.Card,
                        Amount = order.GrandTotal,
                        Tendered = useCash ? Math.Ceiling(order.GrandTotal / 100m) * 100m : order.GrandTotal,
                        Change = useCash ? Math.Ceiling(order.GrandTotal / 100m) * 100m - order.GrandTotal : 0m,
                        EmployeeId = order.EmployeeId,
                        EmployeeName = order.EmployeeName,
                        PaidUtc = order.ClosedUtc ?? openedUtc,
                        CreatedUtc = order.ClosedUtc ?? openedUtc
                    });
                }

                orders.Add(order);
            }

            // Daily stock consumption so the inventory forecast has a real usage history.
            foreach (var ingredient in ingredients)
            {
                var usage = Round(ingredient.CurrentStock * (decimal)(0.05 + rnd.NextDouble() * 0.05));
                if (usage <= 0) continue;

                movements.Add(new StockMovement
                {
                    BranchId = branchId,
                    IngredientId = ingredient.Id,
                    IngredientName = ingredient.Name,
                    Type = StockMovementType.Consumption,
                    Quantity = -usage,
                    UnitCost = ingredient.CostPerUnit,
                    BalanceAfter = ingredient.CurrentStock,
                    Reference = "Sales depletion",
                    OccurredUtc = TimeZoneInfo.ConvertTimeToUtc(day.AddHours(23), TimeZoneInfo.Local),
                    CreatedUtc = day
                });

                if (rnd.NextDouble() < 0.12)
                {
                    var waste = Round(usage * 0.15m);
                    movements.Add(new StockMovement
                    {
                        BranchId = branchId,
                        IngredientId = ingredient.Id,
                        IngredientName = ingredient.Name,
                        Type = StockMovementType.Waste,
                        Quantity = -waste,
                        UnitCost = ingredient.CostPerUnit,
                        BalanceAfter = ingredient.CurrentStock,
                        Reason = "Spoilage / trim loss",
                        OccurredUtc = TimeZoneInfo.ConvertTimeToUtc(day.AddHours(22), TimeZoneInfo.Local),
                        CreatedUtc = day
                    });
                }
            }
        }

        db.Orders.AddRange(orders);
        db.OrderLines.AddRange(orderLines);
        db.Payments.AddRange(payments);
        db.StockMovements.AddRange(movements);

        // Occupied tables keep a link to their open ticket.
        foreach (var table in tables.Where(t => t.Status == TableStatus.Occupied))
        {
            var openOrder = orders.FirstOrDefault(o => o.TableId == table.Id);
            if (openOrder is not null) table.CurrentOrderId = openOrder.Id;
        }

        // ---------- One draft purchase order ----------
        var po = new PurchaseOrder
        {
            BranchId = branchId, Number = $"PO-{now:yyyyMMdd}-001", SupplierId = supplier.Id,
            Status = PurchaseOrderStatus.Draft, OrderedUtc = DateTime.UtcNow,
            CreatedByEmployeeId = admin.Id, Notes = "Weekly dry store top-up"
        };
        db.PurchaseOrders.Add(po);
        db.PurchaseOrderLines.AddRange(
            new PurchaseOrderLine { PurchaseOrderId = po.Id, IngredientId = ing["Flour"].Id, IngredientName = "Flour", Quantity = 25m, UnitCost = ing["Flour"].CostPerUnit },
            new PurchaseOrderLine { PurchaseOrderId = po.Id, IngredientId = ing["Cooking Oil"].Id, IngredientName = "Cooking Oil", Quantity = 10m, UnitCost = ing["Cooking Oil"].CostPerUnit },
            new PurchaseOrderLine { PurchaseOrderId = po.Id, IngredientId = ing["Lettuce"].Id, IngredientName = "Lettuce", Quantity = 6m, UnitCost = ing["Lettuce"].CostPerUnit });

        db.SystemAlerts.Add(new SystemAlert
        {
            BranchId = branchId, Category = "Inventory", Severity = AlertSeverity.Warning,
            Title = "Lettuce below minimum",
            Message = "Lettuce is at 3.5 kg against a minimum of 3 kg. Cover is under two days at current usage.",
            Reference = "ING-007"
        });

        foreach (var customer in customers.Where(c => c.VisitCount > 0))
            customer.LastVisitUtc = DateTime.UtcNow.AddDays(-rnd.Next(1, 20));

        await db.SaveChangesAsync(ct);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static Ingredient NewIngredient(Guid branchId, string name, string sku, string unit, decimal cost, decimal stock, decimal min) =>
        new()
        {
            BranchId = branchId, Name = name, Sku = sku, Unit = unit,
            CostPerUnit = cost, CurrentStock = stock, MinimumStock = min,
            ReorderQuantity = Math.Round(min * 2, 2), IsActive = true
        };

    private static MenuItem NewItem(
        Guid branchId, Category category, TaxRate tax, string name, string sku, decimal price, decimal cost,
        string section, int prepMinutes, int sortOrder, params (string Ingredient, decimal Quantity, string Unit)[] recipe)
    {
        var item = new MenuItem
        {
            BranchId = branchId, CategoryId = category.Id, Name = name, Sku = sku,
            Price = price, CostPrice = cost, TaxRateId = tax.Id,
            TaxRatePercent = tax.RatePercent, IsTaxInclusive = tax.IsInclusive,
            KitchenSection = section, PrepMinutes = prepMinutes, SortOrder = sortOrder,
            IsActive = true, IsAvailable = true, TrackStock = recipe.Length > 0
        };

        item.Recipe.AddRange(recipe.Select(r => new RecipeLine
        {
            MenuItemId = item.Id,
            IngredientName = r.Ingredient,
            Quantity = r.Quantity,
            Unit = r.Unit,
            // IngredientId is resolved after the ingredient list exists (see SeedAsync: FixRecipeIngredientIds).
            WastagePercent = 3m
        }));

        return item;
    }

    private static Employee NewEmployee(Guid branchId, string fullName, string username, EmployeeRole role, string password, decimal hourlyRate, string pin)
    {
        var (hash, salt) = PasswordHasher.Hash(password);
        var (pinHash, _) = PasswordHasher.Hash(pin);

        return new Employee
        {
            BranchId = branchId,
            FullName = fullName,
            Username = username,
            PasswordHash = hash,
            PasswordSalt = salt,
            Role = role.ToString(),
            PinHash = pinHash,
            HourlyRate = hourlyRate,
            IsActive = true
        };
    }
}
