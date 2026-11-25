using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.API.Controllers;

[ApiController, Authorize, Route("api/v1/accounts"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountsController(IAccounts accounts) : ControllerBase
{
    private Guid CurrentId => Guid.Parse(User.FindFirstValue("sub")!);

    [HttpGet("me")]
    public async Task<ActionResult<AccountDto>> Me()
    {
        var account = await accounts.FindAsync(CurrentId);
        return account is null ? NotFound() : Ok(account);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AccountDto>> Find(Guid id)
    {
        // No role bypass on this self-service route; another account stays undisclosed.
        if (id != CurrentId) return NotFound();
        return await Me();
    }

    [HttpPost("me/password"), EnableRateLimiting("authentication")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var errors = await accounts.ChangePasswordAsync(CurrentId, request, HttpContext.TraceIdentifier);
        return errors.Count == 0 ? NoContent() :
            BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]> { ["password"] = errors.ToArray() }));
    }
}




