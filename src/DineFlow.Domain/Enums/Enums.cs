namespace DineFlow.Domain.Enums;

public enum EmployeeRole
{
    Administrator = 0,
    Manager = 1,
    Cashier = 2,
    Waiter = 3,
    Kitchen = 4
}

public enum TableStatus
{
    Available = 0,
    Occupied = 1,
    Reserved = 2,
    Cleaning = 3
}

public enum OrderType
{
    DineIn = 0,
    Takeaway = 1,
    Delivery = 2,
    Pickup = 3
}

public enum OrderStatus
{
    Draft = 0,
    Open = 1,
    SentToKitchen = 2,
    Served = 3,
    Completed = 4,
    Voided = 5,
    Refunded = 6
}

public enum KitchenItemStatus
{
    NotSent = 0,
    Queued = 1,
    Preparing = 2,
    Ready = 3,
    Served = 4
}

public enum PaymentMethod
{
    Cash = 0,
    Card = 1,
    DigitalWallet = 2,
    BankTransfer = 3,
    StoreCredit = 4
}

public enum PaymentStatus
{
    Pending = 0,
    Completed = 1,
    Refunded = 2,
    Failed = 3
}

public enum StockMovementType
{
    Purchase = 0,
    Consumption = 1,
    Adjustment = 2,
    Waste = 3,
    TransferOut = 4,
    TransferIn = 5,
    Opening = 6
}

public enum PurchaseOrderStatus
{
    Draft = 0,
    Ordered = 1,
    PartiallyReceived = 2,
    Received = 3,
    Cancelled = 4
}

public enum ReservationStatus
{
    Booked = 0,
    Seated = 1,
    Completed = 2,
    NoShow = 3,
    Cancelled = 4
}

public enum DiscountType
{
    Percentage = 0,
    FixedAmount = 1
}

public enum SyncStatus
{
    Pending = 0,
    InFlight = 1,
    Succeeded = 2,
    Failed = 3,
    Conflict = 4
}

public enum AlertSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}

public enum CashSessionStatus
{
    Open = 0,
    Closed = 1
}

public enum LoyaltyTier
{
    Bronze = 0,
    Silver = 1,
    Gold = 2,
    Platinum = 3
}
