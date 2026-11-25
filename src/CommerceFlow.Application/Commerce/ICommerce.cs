using CommerceFlow.Contracts.Commerce;
namespace CommerceFlow.Application.Commerce;

public interface ICommerce
{
    Task<CartDto> CartAsync(Guid customer, CancellationToken ct = default);
    Task<CartDto> SetItemAsync(Guid customer, Guid variant, CartItemRequest request, CancellationToken ct = default);
    Task<CartDto> RemoveItemAsync(Guid customer, Guid? variant, CartVersionRequest request, CancellationToken ct = default);
    Task<CheckoutDto> CheckoutAsync(Guid customer, CheckoutRequest request, string correlation, CancellationToken ct = default);
    Task<PaymentDto> PayAsync(Guid customer, Guid order, PaymentRequest request, bool settle, string correlation, CancellationToken ct = default);
    Task<OrderActionDto> CancelAsync(Guid customer, Guid order, OrderActionRequest request, bool refund, string correlation, CancellationToken ct = default);
    Task<OrderDto> OrderAsync(Guid customer, Guid order, CancellationToken ct = default);
    Task<OrderPageDto> OrdersAsync(Guid customer, int page, int pageSize, CancellationToken ct = default);
    Task FulfillAsync(Guid administrator, Guid order, FulfillmentAction action, string correlation, CancellationToken ct = default);
    Task<int> ExpireAsync(int batchSize, CancellationToken ct = default);
}

