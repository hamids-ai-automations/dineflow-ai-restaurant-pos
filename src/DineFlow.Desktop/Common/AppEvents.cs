namespace DineFlow.Desktop.Common;

/// <summary>Lightweight cross-view messaging so the floor plan can hand a bill to the POS view.</summary>
public static class AppEvents
{
    public static event Action<Guid>? OpenOrderRequested;
    public static event Action? OrdersChanged;

    public static void RequestOpenOrder(Guid orderId) => OpenOrderRequested?.Invoke(orderId);
    public static void NotifyOrdersChanged() => OrdersChanged?.Invoke();
}
