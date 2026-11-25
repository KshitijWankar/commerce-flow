namespace CommerceFlow.Infrastructure.Commerce;

// Immutable local idempotency receipt; contains response DTO JSON, never credentials.
public sealed class CommerceOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomerId { get; set; }
    public Guid OrderId { get; set; }
    public string Operation { get; set; } = "";
    public string Key { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string ResponseJson { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

