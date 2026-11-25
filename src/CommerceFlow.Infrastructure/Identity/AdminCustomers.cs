using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Domain.Administration;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;

namespace CommerceFlow.Infrastructure.Identity;
public sealed class AdminCustomers(UserManager<CommerceUser> users,CommerceFlowDbContext db,TimeProvider clock) : IAdminCustomers
{
    public async Task<CustomerDetailDto> FindAsync(Guid id,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var user=await users.FindByIdAsync(id.ToString());
        if(user is null || !await users.IsInRoleAsync(user,CommerceRoles.Customer)) throw new ResourceNotFoundException();
        return new(user.Id,user.Email ?? "",user.IsActive,user.ConcurrencyStamp ?? "",!await users.IsInRoleAsync(user,CommerceRoles.Administrator));
    }
    public async Task SetStateAsync(Guid id,CustomerStateRequest request,Guid actor,string correlation,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length>256) throw new ArgumentException("A bounded reason is required.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var user=await users.FindByIdAsync(id.ToString());
        if(user is null || !await users.IsInRoleAsync(user,CommerceRoles.Customer)) throw new ResourceNotFoundException();
        if(id==actor || await users.IsInRoleAsync(user,CommerceRoles.Administrator))
            throw new ResourceConflictException("Administrator accounts cannot be changed through customer management.");
        if(!string.Equals(user.ConcurrencyStamp,request.Version,StringComparison.Ordinal))
            throw new ResourceConflictException("The customer changed. Reload before editing.");
        var previous=user.IsActive;
        user.IsActive=request.Active;
        var result=await users.UpdateSecurityStampAsync(user);
        if(!result.Succeeded) throw new ResourceConflictException("Customer update conflicted. Reload before retrying.");
        db.AuditLogs.Add(new AuditLog(actor,id,"CustomerStateChanged",correlation,
            System.Text.Json.JsonSerializer.Serialize(new { Before=previous,After=request.Active,request.Reason }),clock.GetUtcNow()));
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
}


