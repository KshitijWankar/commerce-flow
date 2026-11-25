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
public sealed class AdministrationAuthorizationHttpTests
{
    private sealed class Accounts(AccountDto account) : IAccounts
    {
        public Task<bool> ValidateSessionAsync(Guid id,string stamp,IReadOnlyList<string> roles) =>
            Task.FromResult(id==account.Id && stamp=="stamp" && roles.SequenceEqual(account.Roles));
        public Task<AccountDto?> FindAsync(Guid id)=>Task.FromResult<AccountDto?>(account);
        public Task<RegistrationResult> RegisterAsync(RegistrationRequest request,string correlation)=>throw new NotSupportedException();
        public Task<AuthenticatedAccount?> AuthenticateAsync(LoginRequest request)=>throw new NotSupportedException();
        public Task<IReadOnlyList<string>> ChangePasswordAsync(Guid id,ChangePasswordRequest request,string correlation)=>throw new NotSupportedException();
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Report_routes_reject_anonymous_and_customer_requests_before_querying_sql(bool customer)
    {
        var account=new AccountDto(Guid.NewGuid(),"customer@example.test",[CommerceRoles.Customer]);
        await using var app=ApiHost.Build(["--environment","Development","--Commerce:EnableExpiryWorker","false",
            "--Jwt:SigningKey",Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),"--Logging:EventLog:LogLevel:Default","None"],
            services=>services.AddSingleton<IAccounts>(new Accounts(account)));
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        try
        {
            using var client=new HttpClient { BaseAddress=new Uri(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)) };
            if(customer) client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",
                app.Services.GetRequiredService<JwtAccessTokens>().Issue(new(account,"stamp"),DateTimeOffset.UtcNow).AccessToken);
            foreach(var path in new[]{"dashboard","orders","customers","inventory","audit","inventory/"+Guid.NewGuid()+"/movements"})
                Assert.Equal(customer?HttpStatusCode.Forbidden:HttpStatusCode.Unauthorized,
                    (await client.GetAsync("/api/v1/admin/reports/"+path)).StatusCode);
        }
        finally { await app.StopAsync(); }
    }
}

