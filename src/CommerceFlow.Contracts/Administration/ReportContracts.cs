namespace CommerceFlow.Contracts.Administration;
public sealed record StatusCountDto(string Status,int Count);
public sealed record SalesMonthDto(int Year,int Month,decimal Captured,decimal Refunded);
public sealed record DashboardDto(int OrderCount,int CustomerCount,int LowStockCount,decimal Captured,decimal Refunded,
    IReadOnlyList<StatusCountDto> Statuses,IReadOnlyList<SalesMonthDto> Months,DateTimeOffset AsOfUtc)
{ public decimal NetReceipts => Captured-Refunded; }
public sealed record AdminPageDto<T>(IReadOnlyList<T> Items,int Page,int PageSize,int TotalCount);
public sealed record AdminOrderDto(Guid Id,string Number,Guid CustomerId,string Status,decimal Total,DateTimeOffset CreatedAtUtc);
public sealed record AdminCustomerDto(Guid Id,string Email,bool Active);
public sealed record AdminStockDto(Guid Id,Guid VariantId,string Sku,string Name,int Available,int Reserved,int Sold,int Threshold,bool Retired);
public sealed record AdminAuditDto(Guid Id,Guid ActorId,Guid ResourceId,string Action,string CorrelationId,DateTimeOffset AtUtc);
public sealed record AdminMovementDto(Guid Id,string Kind,int AvailableDelta,int ReservedDelta,int SoldDelta,Guid? OrderId,string? Reason,DateTimeOffset AtUtc);

public sealed record AdminHealthDto(bool DatabaseReachable,bool SchemaCurrent,DateTimeOffset CheckedAtUtc);
