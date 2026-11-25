using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.API.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CommerceFlow.API.Controllers;

[ApiController, Route("api/v1/auth"), AllowAnonymous, EnableRateLimiting("authentication"), RequestSizeLimit(4096)]
public sealed class AuthenticationController(IAccounts accounts, JwtAccessTokens tokens, TimeProvider clock) : ControllerBase
{
    [HttpPost("register")]
    public async Task<ActionResult<AccountDto>> Register(RegistrationRequest request)
    {
        var result = await accounts.RegisterAsync(request, HttpContext.TraceIdentifier);
        return result.Account is null
            ? BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]> { ["registration"] = result.Errors.ToArray() }))
            : Created("/api/v1/accounts/me", result.Account);
    }

    [HttpPost("login")]
    public async Task<ActionResult<AccessTokenDto>> Login(LoginRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (!tokens.Configured)
            return Problem(statusCode: 503, title: "Authentication configuration is incomplete.");
        var account = await accounts.AuthenticateAsync(request);
        return account is null ? Unauthorized() : Ok(tokens.Issue(account, clock.GetUtcNow()));
    }
}



