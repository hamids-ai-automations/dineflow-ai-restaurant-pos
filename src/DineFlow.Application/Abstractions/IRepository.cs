using System.Linq.Expressions;
using DineFlow.Domain.Common;
using DineFlow.Domain.Entities;

namespace DineFlow.Application.Abstractions;

/// <summary>
/// Query/persistence abstraction over one aggregate root. Keeping this interface in the
/// application layer means business rules never depend on Entity Framework directly.
/// </summary>
public interface IRepository<T> where T : EntityBase
{
    IQueryable<T> Query();
    IQueryable<T> QueryNoTracking();
    Task<T?> FindAsync(Guid id, CancellationToken ct = default);
    Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default);
    Task<List<T>> ListAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default);
    Task AddAsync(T entity, CancellationToken ct = default);
    Task AddRangeAsync(IEnumerable<T> entities, CancellationToken ct = default);
    void Update(T entity);
    void Remove(T entity);
    Task<int> CountAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default);
}

/// <summary>Order specific reads that need their child collections loaded eagerly.</summary>
public interface IOrderRepository : IRepository<Order>
{
    Task<Order?> GetWithDetailsAsync(Guid orderId, CancellationToken ct = default);
    Task<List<Order>> GetOpenOrdersAsync(Guid branchId, CancellationToken ct = default);
    Task<List<Order>> GetOrdersForDayAsync(Guid branchId, DateOnly day, CancellationToken ct = default);
    Task<List<Order>> GetOrdersInRangeAsync(Guid branchId, DateTime fromUtc, DateTime toExclusiveUtc, CancellationToken ct = default);
    Task<int> NextDailySequenceAsync(Guid branchId, DateOnly day, CancellationToken ct = default);
    Task<List<OrderLine>> GetKitchenQueueAsync(Guid branchId, CancellationToken ct = default);
}

/// <summary>Menu reads used by the POS grid and the pricing engine.</summary>
public interface IMenuRepository
{
    Task<List<MenuItem>> GetFullMenuAsync(Guid branchId, CancellationToken ct = default);
    Task<MenuItem?> GetItemWithOptionsAsync(Guid menuItemId, CancellationToken ct = default);
    Task<List<Category>> GetCategoriesAsync(Guid branchId, CancellationToken ct = default);
}

/// <summary>Inventory reads used for stock deduction and reorder suggestions.</summary>
public interface IInventoryRepository
{
    Task<List<RecipeLine>> GetRecipeAsync(Guid menuItemId, CancellationToken ct = default);
    Task<List<Ingredient>> GetLowStockAsync(Guid branchId, CancellationToken ct = default);
    Task<List<Ingredient>> GetAllAsync(Guid branchId, CancellationToken ct = default);
}

/// <summary>
/// Unit of work exposing repositories and explicit transaction control. Critical financial
/// operations (ticket completion, stock deduction, payment capture) run inside one transaction.
/// </summary>
public interface IUnitOfWork
{
    IRepository<T> Repository<T>() where T : EntityBase;

    IOrderRepository Orders { get; }
    IMenuRepository Menu { get; }
    IInventoryRepository Inventory { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken ct = default);

    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> action, CancellationToken ct = default);
}

/// <summary>Injectable clock so that time-dependent logic is deterministic in tests.</summary>
public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    DateOnly Today { get; }
}

/// <summary>Ambient information about the signed-in operator.</summary>
public interface IUserContext
{
    Guid? EmployeeId { get; }
    string? EmployeeName { get; }
    Guid? BranchId { get; }
    string? Role { get; }
    bool HasPermission(string permission);
    void SignIn(Guid employeeId, string employeeName, Guid branchId, string role, IEnumerable<string> permissions);
    void SignOut();
}
