using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using CommerceFlow.Web.Services;

namespace CommerceFlow.IntegrationTests;
public sealed class BrowserSessionTests
{
    [Fact]
    public async Task Ticket_reference_does_not_contain_token_and_logout_removes_server_state()
    {
        using var store=new BrowserTickets();
        var properties=new AuthenticationProperties { ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(1) };
        properties.StoreTokens([new AuthenticationToken { Name="access_token", Value="test-only-token" }]);
        var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,Guid.NewGuid().ToString())],"Cookies")),properties,CookieAuthenticationDefaults.AuthenticationScheme);
        var key=await store.StoreAsync(ticket);
        Assert.Equal(64,key.Length); Assert.DoesNotContain("test-only-token",key);
        Assert.Equal("test-only-token",(await store.RetrieveAsync(key))!.Properties.GetTokenValue("access_token"));
        await store.RemoveAsync(key); Assert.Null(await store.RetrieveAsync(key));
    }
    [Fact]
    public async Task Expired_or_unknown_ticket_cannot_restore_a_session()
    {
        using var store=new BrowserTickets();
        var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity()),new AuthenticationProperties { ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(-1) },"Cookies");
        var key=await store.StoreAsync(ticket);
        Assert.Null(await store.RetrieveAsync(key)); Assert.Null(await store.RetrieveAsync("unknown"));
    }
}

