using System.ComponentModel.DataAnnotations;
namespace CommerceFlow.Contracts.Identity;

public sealed record ForgotPasswordRequest([Required, EmailAddress, StringLength(254)] string Email);
public sealed record ResetPasswordRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(4096)] string Token,
    [Required, StringLength(128, MinimumLength = 12)] string NewPassword);

