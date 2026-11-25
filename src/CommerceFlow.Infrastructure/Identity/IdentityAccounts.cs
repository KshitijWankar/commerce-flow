using CommerceFlow.Domain.Administration;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
namespace CommerceFlow.Infrastructure.Identity;

public sealed class IdentityAccounts(UserManager<CommerceUser> users, SignInManager<CommerceUser> signIn,
    RoleManager<IdentityRole<Guid>> roles, CommerceFlowDbContext db, TimeProvider clock) : IAccounts
{
    public async Task<RegistrationResult> RegisterAsync(RegistrationRequest request, string correlation)
    {
        if (!await roles.RoleExistsAsync(CommerceRoles.Customer))
            throw new InvalidOperationException("Run the explicit Development seed/role setup before registration.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        var email = request.Email.Trim();
        var user = new CommerceUser { Id = Guid.NewGuid(), Email = email, UserName = email };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return new(null, result.Errors.Select(x => x.Code).ToArray());
        var assigned = await users.AddToRoleAsync(user, CommerceRoles.Customer);
        if (!assigned.Succeeded) throw new InvalidOperationException("Customer role assignment failed.");
        db.AuditLogs.Add(new AuditLog(user.Id, user.Id, "CustomerRegistered", correlation, "{}", clock.GetUtcNow()));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(await Profile(user), []);
    }

    public async Task<AuthenticatedAccount?> AuthenticateAsync(LoginRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive) return null;
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        return result.Succeeded ? new(await Profile(user), (await users.GetSecurityStampAsync(user))!) : null;
    }

    public async Task<bool> ValidateSessionAsync(Guid id, string stamp, IReadOnlyList<string> tokenRoles)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null || !user.IsActive || await users.IsLockedOutAsync(user)) return false;
        if (!string.Equals(await users.GetSecurityStampAsync(user), stamp, StringComparison.Ordinal)) return false;
        var currentRoles = await users.GetRolesAsync(user);
        return currentRoles.Order(StringComparer.Ordinal).SequenceEqual(tokenRoles.Order(StringComparer.Ordinal));
    }

    public async Task<AccountDto?> FindAsync(Guid id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        return user is null || !user.IsActive ? null : await Profile(user);
    }

    public async Task<IReadOnlyList<string>> ChangePasswordAsync(Guid id, ChangePasswordRequest request, string correlation)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null || !user.IsActive) return ["AccountUnavailable"];
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded) return result.Errors.Select(x => x.Code).ToArray();
        db.AuditLogs.Add(new AuditLog(user.Id, user.Id, "PasswordChanged", correlation, "{}", clock.GetUtcNow()));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return [];
    }

    private async Task<AccountDto> Profile(CommerceUser user) =>
        new(user.Id, user.Email!, (await users.GetRolesAsync(user)).ToArray());
}


