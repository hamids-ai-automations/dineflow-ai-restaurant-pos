namespace DineFlow.Domain.Common;

/// <summary>
/// Base type for every persisted aggregate. Identifiers are client-generated GUIDs so that
/// rows created offline keep a stable identity after they are synchronised to the server.
/// </summary>
public abstract class EntityBase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }
}

/// <summary>
/// Marker for entities that belong to a single restaurant branch (or "location").
/// Queries are always scoped by branch to guarantee tenant separation.
/// </summary>
public interface IBranchScoped
{
    Guid BranchId { get; set; }
}

/// <summary>
/// Rounding helper used by pricing so that money never drifts between layers.
/// </summary>
public static class Money
{
    public const int Decimals = 2;

    public static decimal Round(decimal value) =>
        Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

    public static decimal Clamp(decimal value, decimal min, decimal max) =>
        value < min ? min : value > max ? max : value;
}
