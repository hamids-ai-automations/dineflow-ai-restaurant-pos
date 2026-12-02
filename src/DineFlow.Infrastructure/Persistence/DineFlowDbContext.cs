using System.Linq.Expressions;
using DineFlow.Domain.Common;
using DineFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DineFlow.Infrastructure.Persistence;

/// <summary>
/// Entity Framework Core context for DineFlow AI.
///
/// Design rules enforced here:
/// * every table is soft-deleted through a global query filter, so financial history is never lost;
/// * money is stored as decimal(18,4) - never as floating point;
/// * string columns have an explicit maximum length so SQLite and PostgreSQL behave identically;
/// * unique indexes protect business keys (order number, username, SKU, branch code).
/// </summary>
public class DineFlowDbContext : DbContext
{
    public DineFlowDbContext(DbContextOptions<DineFlowDbContext> options) : base(options)
    {
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<RestaurantTable> Tables => Set<RestaurantTable>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    public DbSet<TaxRate> TaxRates => Set<TaxRate>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<MenuItemVariant> MenuItemVariants => Set<MenuItemVariant>();
    public DbSet<ModifierGroup> ModifierGroups => Set<ModifierGroup>();
    public DbSet<ModifierOption> ModifierOptions => Set<ModifierOption>();
    public DbSet<MenuItemModifierGroup> MenuItemModifierGroups => Set<MenuItemModifierGroup>();

    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<RecipeLine> RecipeLines => Set<RecipeLine>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<OrderLineModifier> OrderLineModifiers => Set<OrderLineModifier>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<CashSession> CashSessions => Set<CashSession>();
    public DbSet<OrderStockDeduction> OrderStockDeductions => Set<OrderStockDeduction>();

    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<BranchSetting> BranchSettings => Set<BranchSetting>();

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();
    public DbSet<CustomerFeedback> CustomerFeedbacks => Set<CustomerFeedback>();

    public DbSet<SyncQueueEntry> SyncQueue => Set<SyncQueueEntry>();
    public DbSet<AiInteractionLog> AiInteractionLogs => Set<AiInteractionLog>();
    public DbSet<SystemAlert> SystemAlerts => Set<SystemAlert>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Global money/string conventions.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                {
                    property.SetPrecision(18);
                    property.SetScale(4);
                }
                else if (property.ClrType == typeof(string) && property.GetMaxLength() is null)
                {
                    property.SetMaxLength(512);
                }
            }
        }

        modelBuilder.Entity<Tenant>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Plan).HasMaxLength(40);
        });

        modelBuilder.Entity<Branch>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Code).HasMaxLength(24).IsRequired();
            e.Property(x => x.CurrencyCode).HasMaxLength(8);
            e.Property(x => x.CurrencySymbol).HasMaxLength(8);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasOne(x => x.Tenant).WithMany(t => t.Branches).HasForeignKey(x => x.TenantId);
        });

        modelBuilder.Entity<Zone>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasMany(x => x.Tables).WithOne().HasForeignKey(t => t.ZoneId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RestaurantTable>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.BranchId, x.Name }).IsUnique();
        });

        modelBuilder.Entity<TaxRate>(e => e.Property(x => x.Name).HasMaxLength(60).IsRequired());

        modelBuilder.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.ColorHex).HasMaxLength(16);
            e.HasIndex(x => new { x.BranchId, x.Name }).IsUnique();
        });

        modelBuilder.Entity<MenuItem>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Sku).HasMaxLength(48);
            e.Property(x => x.KitchenSection).HasMaxLength(40);
            e.HasIndex(x => x.Sku);
            e.HasIndex(x => new { x.BranchId, x.CategoryId });
            e.HasOne(x => x.Category).WithMany(c => c.Items).HasForeignKey(x => x.CategoryId);
            e.HasMany(x => x.Variants).WithOne().HasForeignKey(v => v.MenuItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Recipe).WithOne().HasForeignKey(r => r.MenuItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MenuItemVariant>(e => e.Property(x => x.Name).HasMaxLength(60).IsRequired());
        modelBuilder.Entity<ModifierGroup>(e => e.Property(x => x.Name).HasMaxLength(60).IsRequired());
        modelBuilder.Entity<ModifierOption>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.HasOne<ModifierGroup>().WithMany(g => g.Options).HasForeignKey(x => x.ModifierGroupId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<MenuItemModifierGroup>(e =>
            e.HasIndex(x => new { x.MenuItemId, x.ModifierGroupId }).IsUnique());

        modelBuilder.Entity<Ingredient>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Sku).HasMaxLength(48);
            e.Property(x => x.Unit).HasMaxLength(16);
            e.HasIndex(x => new { x.BranchId, x.Sku }).IsUnique();
        });

        modelBuilder.Entity<Supplier>(e => e.Property(x => x.Name).HasMaxLength(160).IsRequired());

        modelBuilder.Entity<PurchaseOrder>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Number).IsUnique();
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockMovement>(e =>
        {
            e.Property(x => x.IngredientName).HasMaxLength(120);
            e.HasIndex(x => new { x.BranchId, x.OccurredUtc });
            e.HasIndex(x => new { x.IngredientId, x.OccurredUtc });
        });

        modelBuilder.Entity<Order>(e =>
        {
            e.Property(x => x.OrderNumber).HasMaxLength(32).IsRequired();
            e.Property(x => x.TableName).HasMaxLength(40);
            e.Property(x => x.EmployeeName).HasMaxLength(120);
            e.HasIndex(x => x.OrderNumber).IsUnique();
            e.HasIndex(x => new { x.BranchId, x.OpenedUtc });
            e.HasIndex(x => new { x.BranchId, x.Status });
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(p => p.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderLine>(e =>
        {
            e.Property(x => x.ItemName).HasMaxLength(160);
            e.HasIndex(x => new { x.OrderId });
            e.HasIndex(x => new { x.KitchenStatus, x.QueuedUtc });
            e.HasMany(x => x.Modifiers).WithOne().HasForeignKey(m => m.OrderLineId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Payment>(e =>
        {
            e.Property(x => x.EmployeeName).HasMaxLength(120);
            e.HasIndex(x => new { x.OrderId });
        });

        modelBuilder.Entity<Employee>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(120).IsRequired();
            e.Property(x => x.Username).HasMaxLength(64).IsRequired();
            e.Property(x => x.Role).HasMaxLength(32);
            e.HasIndex(x => x.Username).IsUnique();
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Action).HasMaxLength(80);
            e.Property(x => x.EntityName).HasMaxLength(80);
            e.HasIndex(x => new { x.BranchId, x.CreatedUtc });
        });

        modelBuilder.Entity<BranchSetting>(e => e.HasIndex(x => new { x.BranchId, x.Key }).IsUnique());

        modelBuilder.Entity<AiInteractionLog>(e =>
        {
            e.Property(x => x.Feature).HasMaxLength(64);
            e.Property(x => x.Provider).HasMaxLength(48);
            e.HasIndex(x => new { x.BranchId, x.CreatedUtc });
        });

        modelBuilder.Entity<SystemAlert>(e => e.HasIndex(x => new { x.BranchId, x.IsRead }));

        // Computed, read-only members must never become columns.
        modelBuilder.Entity<Order>().Ignore(x => x.BalanceDue).Ignore(x => x.IsFullyPaid);
        modelBuilder.Entity<OrderLine>().Ignore(x => x.GrossBeforeDiscount);
        modelBuilder.Entity<Ingredient>().Ignore(x => x.StockValue).Ignore(x => x.IsLowStock);
        modelBuilder.Entity<PurchaseOrder>().Ignore(x => x.Total);
        modelBuilder.Entity<PurchaseOrderLine>().Ignore(x => x.LineTotal);
        modelBuilder.Entity<Shift>().Ignore(x => x.Duration);
        modelBuilder.Entity<Employee>().Ignore(x => x.RoleValue);
        modelBuilder.Entity<Customer>().Ignore(x => x.DaysSinceLastVisit);

        // Soft delete: applied to every entity deriving from EntityBase.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(EntityBase).IsAssignableFrom(entityType.ClrType)) continue;
            if (entityType.BaseType is not null) continue;

            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var filter = Expression.Lambda(
                Expression.Equal(
                    Expression.Property(parameter, nameof(EntityBase.IsDeleted)),
                    Expression.Constant(false)),
                parameter);

            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        TouchTimestamps();
        return base.SaveChangesAsync(ct);
    }

    public override int SaveChanges()
    {
        TouchTimestamps();
        return base.SaveChanges();
    }

    private void TouchTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<EntityBase>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.Id == Guid.Empty) entry.Entity.Id = Guid.NewGuid();
                entry.Entity.CreatedUtc = now;
                entry.Entity.UpdatedUtc = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedUtc = now;
            }
        }
    }
}
