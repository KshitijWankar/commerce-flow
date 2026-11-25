using CommerceFlow.Contracts.Commerce;
namespace CommerceFlow.Application.Commerce;
public interface IAdminCommerce
{
    Task<OrderDto> OrderAsync(Guid id,CancellationToken ct);
    Task<OrderActionDto> CancelAsync(Guid actor,Guid id,OrderActionRequest request,bool refund,string correlation,CancellationToken ct);
}

