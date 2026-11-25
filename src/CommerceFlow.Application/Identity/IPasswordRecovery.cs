using CommerceFlow.Contracts.Identity;
namespace CommerceFlow.Application.Identity;

public interface IPasswordResetDelivery
{
    bool Available { get; }
    Task DeliverAsync(string email, string token, DateTimeOffset expiresAtUtc, CancellationToken ct);
}
public interface IPasswordRecovery
{
    bool Available { get; }
    Task RequestAsync(string email, CancellationToken ct);
    Task<bool> ResetAsync(ResetPasswordRequest request, string correlation, CancellationToken ct);
}

