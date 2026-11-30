using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.Application.Commerce;
public sealed record ProcessingProfile(bool Distributed);
public interface IDistributedCommerce
{
    Task<CartDto> CartAsync(Guid customer,CancellationToken ct=default);
    Task<CartDto> SetItemAsync(Guid customer,Guid variant,CartItemRequest request,CancellationToken ct=default);
    Task<CartDto> RemoveAsync(Guid customer,Guid variant,CartVersionRequest request,CancellationToken ct=default);
    Task<OperationAcceptedDto> CheckoutAsync(Guid customer,CheckoutRequest request,string correlation,CancellationToken ct=default);
    Task<OperationAcceptedDto> PayAsync(Guid customer,Guid order,PaymentRequest request,bool settle,CancellationToken ct=default);
    Task<OperationAcceptedDto> CancelAsync(Guid customer,Guid order,OrderActionRequest request,bool refund,bool administrator=false,CancellationToken ct=default);
    Task<DistributedOrderDto> FindAsync(Guid customer,Guid order,bool administrator=false,CancellationToken ct=default);
    Task<IReadOnlyList<DistributedOrderDto>> ListAsync(Guid customer,bool administrator=false,CancellationToken ct=default);
    Task FulfillAsync(Guid actor,Guid order,FulfillmentAction action,CancellationToken ct=default);
    Task<int> ReconcileAsync(CancellationToken ct=default);
    Task<int> ExpireAsync(CancellationToken ct=default);
}

public sealed record DistributedCheckoutOptions(TimeSpan ReservationLifetime);
