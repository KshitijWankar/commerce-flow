using CommerceFlow.Contracts.Administration;
namespace CommerceFlow.Application.Administration;
public interface IAdminCustomers
{
    Task<CustomerDetailDto> FindAsync(Guid id,CancellationToken ct);
    Task SetStateAsync(Guid id,CustomerStateRequest request,Guid actor,string correlation,CancellationToken ct);
}

