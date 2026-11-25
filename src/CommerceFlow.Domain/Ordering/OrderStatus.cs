namespace CommerceFlow.Domain.Ordering;

public enum OrderStatus
{
    Pending, InventoryReserved, PaymentPending, Confirmed, Processing,
    Shipped, Delivered, Cancelled, Failed, Refunded
}

