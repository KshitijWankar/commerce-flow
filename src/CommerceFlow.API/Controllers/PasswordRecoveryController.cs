using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CommerceFlow.API.Controllers;

[ApiController, AllowAnonymous, Route("api/v1/auth/password"), EnableRateLimiting("authentication"),
 RequestSizeLimit(8192), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PasswordRecoveryController(IPasswordRecovery recovery) : ControllerBase
{
    [HttpPost("forgot")]
    public async Task<IActionResult> Forgot(ForgotPasswordRequest request, CancellationToken ct)
    {
        if (!recovery.Available) return Problem(statusCode: 503, title: "Password recovery delivery is not configured.");
        await recovery.RequestAsync(request.Email, ct);
        // No token/address/account existence is ever returned here.
        return Accepted();
    }
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(ResetPasswordRequest request, CancellationToken ct)
    {
        if (!recovery.Available) return Problem(statusCode: 503, title: "Password recovery delivery is not configured.");
        return await recovery.ResetAsync(request, HttpContext.TraceIdentifier, ct) ? NoContent() :
            BadRequest(new ProblemDetails { Status = 400, Title = "Password reset failed." });
    }
}

