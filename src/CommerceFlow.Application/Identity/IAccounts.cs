using CommerceFlow.Contracts.Identity;
namespace CommerceFlow.Application.Identity;

public sealed record AuthenticatedAccount(AccountDto Account, string SecurityStamp);
public sealed record RegistrationResult(AccountDto? Account, IReadOnlyList<string> Errors);
public interface IAccounts
{
    Task<RegistrationResult> RegisterAsync(RegistrationRequest request, string correlation);
    Task<AuthenticatedAccount?> AuthenticateAsync(LoginRequest request);
    Task<bool> ValidateSessionAsync(Guid id, string stamp, IReadOnlyList<string> tokenRoles);
    Task<AccountDto?> FindAsync(Guid id);
    Task<IReadOnlyList<string>> ChangePasswordAsync(Guid id, ChangePasswordRequest request, string correlation);
}


