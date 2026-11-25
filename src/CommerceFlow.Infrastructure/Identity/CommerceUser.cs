using Microsoft.AspNetCore.Identity;
namespace CommerceFlow.Infrastructure.Identity;

// Identity, not Domain, owns password hashing, stamps, normalization and lockout.
public sealed class CommerceUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
}

