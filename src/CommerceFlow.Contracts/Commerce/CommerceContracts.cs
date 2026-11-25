using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
namespace CommerceFlow.Contracts.Commerce;

[JsonConverter(typeof(JsonStringEnumConverter<SimulatedPaymentOutcome>))]
public enum SimulatedPaymentOutcome { Success, Failure, Pending }
[JsonConverter(typeof(JsonStringEnumConverter<FulfillmentAction>))]
public enum FulfillmentAction { Process, Ship, Deliver }
public sealed record CartItemRequest([Range(1, 1000)] int Quantity,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record CartVersionRequest([Required, Base64String, StringLength(12, MinimumLength = 12)] string Version);
public sealed record ShippingDto([Required, StringLength(200)] string Recipient,
    [Required, StringLength(200)] string Line1, [StringLength(200)] string? Line2,
    [Required, StringLength(100)] string City, [Required, StringLength(100)] string Region,
    [Required, StringLength(20)] string PostalCode,
    [Required, RegularExpression("^[A-Z]{2}$")] string CountryCode);
public sealed record CheckoutRequest(
    [Required, StringLength(80, MinimumLength = 8)] string IdempotencyKey,
    [Required, Base64String, StringLength(12, MinimumLength = 12)] string CartVersion,
    [Required, RegularExpression("^[A-F0-9]{64}$")] string Quote,
    [Required] ShippingDto Shipping);
public sealed record PaymentRequest([Required, StringLength(80, MinimumLength = 8)] string IdempotencyKey,
    [EnumDataType(typeof(SimulatedPaymentOutcome))] SimulatedPaymentOutcome Outcome);
public sealed record OrderActionRequest([Required, StringLength(80, MinimumLength = 8)] string IdempotencyKey,
    [Required, StringLength(256)] string Reason);
public sealed record FulfillmentRequest([EnumDataType(typeof(FulfillmentAction))] FulfillmentAction Action);
public sealed record CartLineDto(Guid VariantId, string Sku, string Name, int Quantity, decimal UnitPrice, int Available, bool AvailableForSale);
public sealed record CartDto(Guid Id, string Version, string Quote, DateTimeOffset ExpiresAtUtc,
    IReadOnlyList<CartLineDto> Items, decimal Total, string Currency = "INR");
public sealed record CheckoutDto(Guid OrderId, string OrderNumber, string Status, decimal Total,
    DateTimeOffset ReservationExpiresAtUtc, string Currency = "INR");
public sealed record PaymentDto(Guid Id, Guid OrderId, decimal Amount, string State, string OrderStatus, string? Reason);
public sealed record OrderActionDto(Guid OrderId, string Status, Guid? RefundId, decimal RefundedAmount);
public sealed record OrderLineDto(Guid VariantId, string Sku, string Name, int Quantity, decimal UnitPrice);
public sealed record StatusChangeDto(string? From, string To, DateTimeOffset OccurredAtUtc, string Reason);
public sealed record RefundDto(Guid Id, decimal Amount, string Reason, DateTimeOffset CreatedAtUtc);
public sealed record OrderDto(Guid Id, string OrderNumber, string Status, decimal Total, string Currency,
    DateTimeOffset CreatedAtUtc, ShippingDto Shipping, IReadOnlyList<OrderLineDto> Items,
    IReadOnlyList<StatusChangeDto> History, PaymentDto? Payment, RefundDto? Refund)
{ public Guid CustomerId { get; init; } }
public sealed record OrderSummaryDto(Guid Id, string OrderNumber, string Status, decimal Total, DateTimeOffset CreatedAtUtc);
public sealed record OrderPageDto(IReadOnlyList<OrderSummaryDto> Items, int Page, int PageSize, int TotalCount);


