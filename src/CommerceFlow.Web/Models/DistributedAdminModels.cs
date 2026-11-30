using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.Web.Models;

public sealed record DistributedStockModel(StockStatusDto Stock, IReadOnlyList<StockMovementDto> Movements);
public sealed record DistributedMessagesModel(string Owner, IReadOnlyList<QuarantinedMessageDto> Messages);
