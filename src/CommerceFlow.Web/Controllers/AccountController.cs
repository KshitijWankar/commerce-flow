using System.Security.Claims;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Models;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CommerceFlow.Web.Controllers;

[ResponseCache(NoStore=true, Location=ResponseCacheLocation.None)]
[RequestSizeLimit(16384)]
public sealed class AccountController(AccountApi api, Notifications.NotificationConnections? connections=null) : Controller
{
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    [HttpGet] public IActionResult Login(string? returnUrl = null) { ModelState.Remove(nameof(SignInForm.ReturnUrl)); return View(new SignInForm { ReturnUrl=Url.IsLocalUrl(returnUrl) ? returnUrl : null }); }
    [HttpPost, EnableRateLimiting("accounts")]
    public async Task<IActionResult> Login(SignInForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(form);
        try
        {
            using var response = await api.SendAsync(HttpMethod.Post, "api/v1/auth/login", new LoginRequest(form.Email, form.Password), null, ct);
            if (response.IsSuccessStatusCode)
            {
                var token = await response.Content.ReadFromJsonAsync<AccessTokenDto>(ct);
                if(token is not null && token.ExpiresAtUtc > DateTimeOffset.UtcNow)
                {
                    var account = await api.CurrentAsync(token.AccessToken, ct);
                    if(account is not null)
                    {
                        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, account.Id.ToString()), new(ClaimTypes.Name, account.Email) };
                        claims.AddRange(account.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
                        var properties = new AuthenticationProperties { ExpiresUtc=token.ExpiresAtUtc, IsPersistent=false, AllowRefresh=false };
                        properties.StoreTokens([new AuthenticationToken { Name="access_token", Value=token.AccessToken }]);
                        await HttpContext.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)), properties);
                        return Url.IsLocalUrl(form.ReturnUrl) ? LocalRedirect(form.ReturnUrl!) : RedirectToAction(nameof(Index));
                    }
                }
            }
            ModelState.AddModelError("", "Sign-in failed. Check your credentials or try again later.");
        }
        catch(System.Text.Json.JsonException) { ModelState.AddModelError("", "The account service returned an invalid response. Please try again."); }
        catch(HttpRequestException) { ModelState.AddModelError("", "The account service is unavailable. Please try again."); }
        catch(OperationCanceledException) when (!ct.IsCancellationRequested) { ModelState.AddModelError("", "The account service timed out. Please try again."); }
        form.Password=""; ModelState.Remove(nameof(form.Password));
        return View(form);
    }
    [HttpGet] public IActionResult Register() => View(new RegisterForm());
    [HttpPost, EnableRateLimiting("accounts")]
    public async Task<IActionResult> Register(RegisterForm form, CancellationToken ct)
    {
        if(!ModelState.IsValid) return View(form);
        if(await Submit("api/v1/auth/register",new RegistrationRequest(form.Email,form.Password),null,ct))
            return RedirectToAction(nameof(Login));
        form.Password=""; form.ConfirmPassword="";
        ModelState.Remove(nameof(form.Password)); ModelState.Remove(nameof(form.ConfirmPassword));
        return View(form);
    }
    [HttpGet] public IActionResult Forgot() => View(new RecoveryForm());
    [HttpPost, EnableRateLimiting("accounts")]
    public async Task<IActionResult> Forgot(RecoveryForm form, CancellationToken ct)
    {
        if(!ModelState.IsValid) return View(form);
        if(await Submit("api/v1/auth/password/forgot",new ForgotPasswordRequest(form.Email),null,ct))
            return View("Message","If the account is eligible, recovery instructions have been sent. In local development, check the private simulated email outbox.");
        return View(form);
    }
    [HttpGet] public IActionResult Reset() => View(new ResetForm());
    [HttpPost, EnableRateLimiting("accounts")]
    public async Task<IActionResult> Reset(ResetForm form, CancellationToken ct)
    {
        if(!ModelState.IsValid) return View(form);
        if(await Submit("api/v1/auth/password/reset",new ResetPasswordRequest(form.Email,form.Token,form.NewPassword),null,ct))
            return View("Message","Password reset completed. You can now sign in.");
        form.NewPassword=""; ModelState.Remove(nameof(form.NewPassword)); return View(form);
    }
    [Authorize, HttpGet] public IActionResult Index() => View(new PasswordForm());
    [Authorize, HttpPost]
    public async Task<IActionResult> Password(PasswordForm form,CancellationToken ct)
    {
        if(!ModelState.IsValid) return View("Index",form);
        var token=await HttpContext.GetTokenAsync("access_token");
        if(await Submit("api/v1/accounts/me/password",new ChangePasswordRequest(form.CurrentPassword,form.NewPassword),token,ct))
        {
            connections?.Disconnect(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)); await HttpContext.SignOutAsync(Scheme);
            return RedirectToAction(nameof(Login));
        }
        form.CurrentPassword=""; form.NewPassword="";
        ModelState.Remove(nameof(form.CurrentPassword)); ModelState.Remove(nameof(form.NewPassword));
        return View("Index",form);
    }
    [Authorize, HttpPost] public async Task<IActionResult> Logout()
    { connections?.Disconnect(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)); await HttpContext.SignOutAsync(Scheme); return RedirectToAction("Index","Home"); }
    [HttpGet] public IActionResult Denied() { Response.StatusCode=403; return View("Message","You do not have access to this page."); }
    private async Task<bool> Submit(string path,object body,string? token,CancellationToken ct)
    {
        try
        {
            using var response=await api.SendAsync(HttpMethod.Post,path,body,token,ct);
            if(response.IsSuccessStatusCode) return true;
            ModelState.AddModelError("","The request could not be completed. Check your information and try again.");
        }
        catch(System.Text.Json.JsonException) { ModelState.AddModelError("", "The account service returned an invalid response. Please try again."); }
        catch(HttpRequestException) { ModelState.AddModelError("","The account service is unavailable. Please try again."); }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { ModelState.AddModelError("","The account service timed out. Please try again."); }
        return false;
    }
}



