using CommerceFlow.Contracts.Distributed.V1;
namespace CommerceFlow.Payments.Application;

public interface IPaymentStatus
{
    Task<PaymentStatusDto?> FindAsync(Guid order,CancellationToken ct=default);
}
