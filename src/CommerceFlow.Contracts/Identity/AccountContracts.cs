using System.ComponentModel.DataAnnotations;
namespace CommerceFlow.Contracts.Identity;

public static class CommerceRoles
{
    public const string Customer = "Customer";
    public const string Administrator = "Administrator";
}
public sealed record RegistrationRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128, MinimumLength = 12)] string Password);
public sealed record LoginRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128)] string Password);
public sealed record ChangePasswordRequest(
    [Required, StringLength(128)] string CurrentPassword,
    [Required, StringLength(128, MinimumLength = 12)] string NewPassword);
public sealed record AccountDto(Guid Id, string Email, IReadOnlyList<string> Roles);
public sealed record AccessTokenDto(string AccessToken, DateTimeOffset ExpiresAtUtc, string TokenType = "Bearer");


