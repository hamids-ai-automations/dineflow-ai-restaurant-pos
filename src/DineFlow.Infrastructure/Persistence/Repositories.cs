using System.Linq.Expressions;
using DineFlow.Application.Abstractions;
using DineFlow.Domain.Common;
using DineFlow.Domain.Entities;
using DineFlow.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DineFlow.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of the generic repository. Deletes are soft: the row is flagged and the
/// global query filter hides it, so historical receipts keep resolving their menu items.
/// </summary>
public class Repository<T> : IRepository<T> where T : EntityBase
{
    private readonly DineFlowDbContext _db;
    private readonly DbSet<T> _set;

    public Repository(DineFlowDbContext db)
    {
        _db = db;
        _set = db.Set<T>();
    }

    protected DineFlowDbContext Context => _db;

    public IQueryable<T> Query() => _set.AsQueryable();

    public IQueryable<T> QueryNoTracking() => _set.AsNoTracking();

    public Task<T?> FindAsync(Guid id, CancellationToken ct = default) =>
        _set.FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default) =>
        _set.FirstOrDefaultAsync(predicate, ct);

    public Task<List<T>> ListAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default) =>
        _set.Where(predicate).ToListAsync(ct);

    public async Task AddAsync(T entity, CancellationToken ct = default) =>
        await _set.AddAsync(entity, ct);

    public async Task AddRangeAsync(IEnumerable<T> entities, CancellationToken ct = default) =>
        await _set.AddRangeAsync(entities, ct);

    public void Update(T entity) => _set.Update(entity);

    public void Remove(T entity)
    {
        entity.IsDeleted = true;
        entity.UpdatedUtc = DateTime.UtcNow;
        _set.Update(entity);
    }

    public Task<int> CountAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default) =>
        predicate is null ? _set.CountAsync(ct) : _set.CountAsync(predicate, ct);
}

public class OrderRepository : Repository<Order>, IOrderRepository
{
    public OrderRepository(DineFlowDbContext db) : base(db)
    {
    }

    public Task<Order?> GetWithDetailsAsync(Guid orderId, CancellationToken ct = default) =>
        Context.Orders
            .Include(o => o.Lines).ThenInclude(l => l.Modifiers)
            .Include(o => o.Payments)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct);

    public Task<List<Order>> GetOpenOrdersAsync(Guid branchId, CancellationToken ct = default) =>
        Context.Orders
            .AsNoTracking()
            .Include(o => o.Lines)
            .Where(o => o.BranchId == branchId &&
                        (o.Status == OrderStatus.Open || o.Status == OrderStatus.SentToKitchen || o.Status == OrderStatus.Served))
            .OrderBy(o => o.OpenedUtc)
            .ToListAsync(ct);

    public Task<List<Order>> GetOrdersForDayAsync(Guid branchId, DateOnly day, CancellationToken ct = default)
    {
        var (from, to) = LocalDayRangeUtc(day);
        return GetOrdersInRangeAsync(branchId, from, to, ct);
    }

    public Task<List<Order>> GetOrdersInRangeAsync(Guid branchId, DateTime fromUtc, DateTime toExclusiveUtc, CancellationToken ct = default) =>
        Context.Orders
            .AsNoTracking()
            .Include(o => o.Lines)
            .Include(o => o.Payments)
            .Where(o => o.BranchId == branchId &&
                        o.OpenedUtc >= fromUtc &&
                        o.OpenedUtc < toExclusiveUtc)
            .OrderBy(o => o.OpenedUtc)
            .ToListAsync(ct);

    public async Task<int> NextDailySequenceAsync(Guid branchId, DateOnly day, CancellationToken ct = default)
    {
        var (from, to) = LocalDayRangeUtc(day);
        var max = await Context.Orders
            .Where(o => o.BranchId == branchId && o.OpenedUtc >= from && o.OpenedUtc < to)
            .Select(o => (int?)o.DailySequence)
            .MaxAsync(ct);

        return (max ?? 0) + 1;
    }

    public Task<List<OrderLine>> GetKitchenQueueAsync(Guid branchId, CancellationToken ct = default) =>
        Context.OrderLines
            .AsNoTracking()
            .Where(l => l.KitchenStatus == KitchenItemStatus.Queued || l.KitchenStatus == KitchenItemStatus.Preparing)
            .Join(Context.Orders.Where(o => o.BranchId == branchId), l => l.OrderId, o => o.Id, (l, o) => new { l, o })
            .OrderBy(x => x.l.QueuedUtc)
            .Select(x => x.l)
            .ToListAsync(ct);

    internal static (DateTime FromUtc, DateTime ToUtc) LocalDayRangeUtc(DateOnly day)
    {
        var localStart = day.ToDateTime(TimeOnly.MinValue);
        var localEnd = localStart.AddDays(1);
        var tz = TimeZoneInfo.Local;
        return (
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localStart, DateTimeKind.Unspecified), tz),
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localEnd, DateTimeKind.Unspecified), tz));
    }
}

public class MenuRepository : IMenuRepository
{
    private readonly DineFlowDbContext _db;

    public MenuRepository(DineFlowDbContext db) => _db = db;

    public Task<List<MenuItem>> GetFullMenuAsync(Guid branchId, CancellationToken ct = default) =>
        _db.MenuItems
            .AsNoTracking()
            .Include(m => m.Variants)
            .Include(m => m.Category)
            .Where(m => m.BranchId == branchId && m.IsActive)
            .OrderBy(m => m.SortOrder)
            .ToListAsync(ct);

    public Task<MenuItem?> GetItemWithOptionsAsync(Guid menuItemId, CancellationToken ct = default) =>
        _db.MenuItems
            .AsNoTracking()
            .Include(m => m.Variants)
            .Include(m => m.Recipe)
            .FirstOrDefaultAsync(m => m.Id == menuItemId, ct);

    public Task<List<Category>> GetCategoriesAsync(Guid branchId, CancellationToken ct = default) =>
        _db.Categories
            .AsNoTracking()
            .Where(c => c.BranchId == branchId && c.IsActive)
            .OrderBy(c => c.SortOrder)
            .ToListAsync(ct);
}

public class InventoryRepository : IInventoryRepository
{
    private readonly DineFlowDbContext _db;

    public InventoryRepository(DineFlowDbContext db) => _db = db;

    public Task<List<RecipeLine>> GetRecipeAsync(Guid menuItemId, CancellationToken ct = default) =>
        _db.RecipeLines.AsNoTracking().Where(r => r.MenuItemId == menuItemId).ToListAsync(ct);

    public Task<List<Ingredient>> GetLowStockAsync(Guid branchId, CancellationToken ct = default) =>
        _db.Ingredients
            .AsNoTracking()
            .Where(i => i.BranchId == branchId && i.IsActive && i.CurrentStock <= i.MinimumStock)
            // SQLite cannot ORDER BY a decimal column; project to double instead.
            .OrderBy(i => (double)i.CurrentStock)
            .ToListAsync(ct);

    public Task<List<Ingredient>> GetAllAsync(Guid branchId, CancellationToken ct = default) =>
        _db.Ingredients
            .AsNoTracking()
            .Where(i => i.BranchId == branchId && i.IsActive)
            .OrderBy(i => i.Name)
            .ToListAsync(ct);
}

/// <summary>
/// Transactional unit of work. Financial operations (complete ticket, deduct stock, capture
/// payment) are wrapped so a crash mid-way can never leave half-posted books.
/// </summary>
public class UnitOfWork : IUnitOfWork
{
    private readonly DineFlowDbContext _db;
    private readonly Dictionary<Type, object> _cache = new();
    private IOrderRepository? _orders;
    private IMenuRepository? _menu;
    private IInventoryRepository? _inventory;

    public UnitOfWork(DineFlowDbContext db) => _db = db;

    public IRepository<T> Repository<T>() where T : EntityBase
    {
        if (_cache.TryGetValue(typeof(T), out var existing)) return (IRepository<T>)existing;

        var repo = new Repository<T>(_db);
        _cache[typeof(T)] = repo;
        return repo;
    }

    public IOrderRepository Orders => _orders ??= new OrderRepository(_db);

    public IMenuRepository Menu => _menu ??= new MenuRepository(_db);

    public IInventoryRepository Inventory => _inventory ??= new InventoryRepository(_db);

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken ct = default)
    {
        await ExecuteInTransactionAsync(async token =>
        {
            await action(token);
            return true;
        }, ct);
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> action, CancellationToken ct = default)
    {
        if (_db.Database.CurrentTransaction is not null)
            return await action(ct); // already inside a transaction: join it

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await action(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }
}
