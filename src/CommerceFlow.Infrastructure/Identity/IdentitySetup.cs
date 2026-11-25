using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Identity;
namespace CommerceFlow.Infrastructure.Identity;

public static class IdentitySetup
{
    public static async Task EnsureRolesAsync(RoleManager<IdentityRole<Guid>> roles)
    {
        foreach (var name in new[] { CommerceRoles.Customer, CommerceRoles.Administrator })
        {
            if (await roles.RoleExistsAsync(name)) continue;
            var result = await roles.CreateAsync(new IdentityRole<Guid>(name) { Id = Guid.NewGuid() });
            if (!result.Succeeded && !await roles.RoleExistsAsync(name))
                throw new InvalidOperationException("Could not initialize Identity roles.");
        }
    }

    // Explicit operator command only; no default account or password exists.
    public static async Task ProvisionAdministratorAsync(UserManager<CommerceUser> users, string email, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new CommerceUser { Id = Guid.NewGuid(), Email = email.Trim(), UserName = email.Trim() };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded) throw new InvalidOperationException("Administrator creation failed: " +
                string.Join(", ", created.Errors.Select(x => x.Code)));
        }
        else if (!user.IsActive || !await users.CheckPasswordAsync(user, password))
            throw new InvalidOperationException("Existing account credentials do not match administrator provisioning.");
        var missing = new[] { CommerceRoles.Customer, CommerceRoles.Administrator }
            .Except(await users.GetRolesAsync(user)).ToArray();
        var assigned = await users.AddToRolesAsync(user, missing);
        if (!assigned.Succeeded) throw new InvalidOperationException("Administrator role assignment failed.");
        // Existing access tokens must not survive privilege changes.
        var stamped = await users.UpdateSecurityStampAsync(user);
        if (!stamped.Succeeded) throw new InvalidOperationException("Session invalidation failed.");
    }
}


