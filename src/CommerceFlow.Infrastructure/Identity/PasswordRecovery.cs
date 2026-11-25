using System.Security.Cryptography;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Domain.Administration;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace CommerceFlow.Infrastructure.Identity;

public sealed class PasswordRecovery(UserManager<CommerceUser> users, CommerceFlowDbContext db,
    IPasswordResetDelivery delivery, TimeProvider clock, ILogger<PasswordRecovery> logger) : IPasswordRecovery
{
    public bool Available => delivery.Available;

    public async Task RequestAsync(string email, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || !user.IsActive) return;
        try
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            await delivery.DeliverAsync(user.Email!, token, clock.GetUtcNow().AddMinutes(15), ct);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Never log address, token, contents or exception details. API still
            // returns the same response, so a delivery failure discloses no account.
            logger.LogWarning("Development password reset delivery failed.");
        }
    }

    public async Task<bool> ResetAsync(ResetPasswordRequest request, string correlation, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded) return false;
        if (!(await users.SetLockoutEndDateAsync(user, null)).Succeeded ||
            !(await users.ResetAccessFailedCountAsync(user)).Succeeded)
            throw new InvalidOperationException("Password recovery could not restore account access.");
        db.AuditLogs.Add(new AuditLog(user.Id, user.Id, "PasswordReset", correlation, "{}", clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}


