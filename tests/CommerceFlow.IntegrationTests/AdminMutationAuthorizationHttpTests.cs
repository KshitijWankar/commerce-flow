using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CommerceFlow.API;
using CommerceFlow.API.Security;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
namespace CommerceFlow.IntegrationTests;
public sealed class AdminMutationAuthorizationHttpTests
{
    private sealed class Accounts(AccountDto account) : IAccounts
    {
        public Task<bool> ValidateSessionAsync(Guid id,string stamp,IReadOnlyList<string> roles)=>Task.FromResult(id==account.Id && stamp=="stamp");
        public Task<AccountDto?> FindAsync(Guid id)=>Task.FromResult<AccountDto?>(account);
        public Task<RegistrationResult> RegisterAsync(RegistrationRequest request,string correlation)=>throw new NotSupportedException();
        public Task<AuthenticatedAccount?> AuthenticateAsync(LoginRequest request)=>throw new NotSupportedException();
        public Task<IReadOnlyList<string>> ChangePasswordAsync(Guid id,ChangePasswordRequest request,string correlation)=>throw new NotSupportedException();
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Administration_mutations_never_allow_anonymous_or_customer_access(bool authenticated)
    {
        var account=new AccountDto(Guid.NewGuid(),"buyer@example.test",[CommerceRoles.Customer]);
        await using var app=ApiHost.Build(["--environment","Development","--Commerce:EnableExpiryWorker","false","--Jwt:SigningKey",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),"--Logging:EventLog:LogLevel:Default","None"],
            services=>services.AddSingleton<IAccounts>(new Accounts(account)));
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();
        try
        {
            using var client=new HttpClient { BaseAddress=new Uri(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) };
            if(authenticated) client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",
                app.Services.GetRequiredService<JwtAccessTokens>().Issue(new(account,"stamp"),DateTimeOffset.UtcNow).AccessToken);
            var id=Guid.NewGuid();
            foreach(var route in new[]{("PUT",$"products/{id}/variants/{id}"),("POST",$"inventory/{id}/adjustments"),
                ("PUT",$"customers/{id}/state"),("GET",$"customers/{id}"),("GET",$"orders/{id}"),
                ("POST",$"orders/{id}/refund"),("POST",$"orders/{id}/cancel"),("GET","reports/products"),("GET","reports/categories"),("GET",$"reports/resources/{id}/audit")})
            {
                using var request=new HttpRequestMessage(new HttpMethod(route.Item1),"/api/v1/admin/"+route.Item2) { Content=new StringContent("{}",System.Text.Encoding.UTF8,"application/json") };
                using var response=await client.SendAsync(request);
                Assert.Equal(authenticated?HttpStatusCode.Forbidden:HttpStatusCode.Unauthorized,response.StatusCode);
            }
        }
        finally { await app.StopAsync(); }
    }
}

