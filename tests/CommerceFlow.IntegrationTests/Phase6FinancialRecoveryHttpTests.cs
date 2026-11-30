using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
public sealed class Phase6FinancialRecoveryHttpTests
{
    private sealed class Backend(string operation,string fault) : HttpMessageHandler
    {
        public Guid OrderId {get;}=Guid.NewGuid();
        public List<string> Commands {get;}=[];
        public bool Hidden {get;set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;
            if(path=="/api/v1/auth/register")return new(HttpStatusCode.Created);
            if(path=="/api/v1/auth/login")return new(HttpStatusCode.OK){Content=JsonContent.Create(new AccessTokenDto("fixture-only",DateTimeOffset.UtcNow.AddMinutes(5)))};
            Assert.Equal("fixture-only",request.Headers.Authorization?.Parameter);
            if(path=="/api/v1/accounts/me")return new(HttpStatusCode.OK){Content=JsonContent.Create(new AccountDto(UserId,"recovery@example.test",[CommerceRoles.Customer,CommerceRoles.Administrator]))};
            var expected=operation=="admin-refund"?"/api/v1/admin/orders/":"/api/v1/orders/";
            var suffix=operation switch{"payment"=>"payment","settle"=>"payment/settle","admin-refund"=>"refund",_=>operation};
            Assert.Equal(expected+OrderId+"/"+suffix,path);
            if(Hidden) return new(HttpStatusCode.NotFound);
            Commands.Add(await request.Content!.ReadAsStringAsync(ct));
            if(Commands.Count==1)
            {
                if(fault=="timeout")throw new TaskCanceledException("Fixture lost response");
                if(fault=="malformed")return new(HttpStatusCode.OK){Content=new StringContent("[]",System.Text.Encoding.UTF8,"application/json")};
                return new(fault=="conflict"?HttpStatusCode.Conflict:HttpStatusCode.ServiceUnavailable);
            }
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new{orderId=OrderId})};
        }
        public Guid UserId {get;}=Guid.NewGuid();
    }
    [Theory]
    [InlineData("payment","timeout")]
    [InlineData("payment","malformed")]
    [InlineData("payment","conflict")]
    [InlineData("settle","timeout")]
    [InlineData("settle","malformed")]
    [InlineData("cancel","timeout")]
    [InlineData("cancel","malformed")]
    [InlineData("refund","timeout")]
    [InlineData("refund","malformed")]
    [InlineData("admin-refund","timeout")]
    [InlineData("admin-refund","malformed")]
    [InlineData("admin-refund","unavailable")]
    public async Task Financial_forms_preserve_original_command_after_uncertain_response_and_retry_explicitly(string operation,string fault)
    {
        var backend=new Backend(operation,fault);
        await using var web=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Logging:EventLog:LogLevel:Default","None"],
            services=>{services.AddDataProtection().UseEphemeralDataProtectionProvider();services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(()=>backend);});
        web.Urls.Add("http://127.0.0.1:0");await web.StartAsync();
        try
        {
            using var browser=new CommerceBrowser(new(Assert.Single(web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)));
            await browser.RegisterAndLogin();var page=await browser.Page("/Account");
            var path=(operation=="admin-refund"?"/AdminManage/":"/Store/")+(operation is "payment" or "settle"?"Payment":"Cancel");
            var key=Guid.NewGuid().ToString("N");
            var fields=new Dictionary<string,string> {["id"]=backend.OrderId.ToString(),["IdempotencyKey"]=key,
                ["Outcome"]="Success",["settle"]=(operation=="settle").ToString(),["refund"]=(operation is "refund" or "admin-refund").ToString(),
                ["Reason"]="Original <reason>",["Total"]="0",["CustomerId"]=Guid.NewGuid().ToString()};
            string retry;
            using(var failed=await browser.Submit(page,path,new(fields)))
            {
                Assert.Equal(fault=="conflict"?HttpStatusCode.Conflict:HttpStatusCode.ServiceUnavailable,failed.StatusCode);
                retry=await failed.Content.ReadAsStringAsync();
            }
            Assert.Single(backend.Commands);Assert.Contains("Retry original operation",retry);
            Assert.Equal(key,CommerceBrowser.Field(retry,"IdempotencyKey"));
            Assert.DoesNotContain("Original <reason>",retry);
            fields["IdempotencyKey"]=CommerceBrowser.Field(retry,"IdempotencyKey");
            using var recovered=await browser.Submit(retry,path,fields);
            Assert.Equal(HttpStatusCode.Redirect,recovered.StatusCode);
            Assert.Equal(2,backend.Commands.Count);Assert.Equal(backend.Commands[0],backend.Commands[1]);
            Assert.DoesNotContain("Total",backend.Commands[0]);Assert.DoesNotContain("CustomerId",backend.Commands[0]);
            backend.Hidden=true;
            using var denied=await browser.Submit(retry,path,new(fields));
            Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
            var deniedHtml=await denied.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Retry original operation",deniedHtml);
            Assert.DoesNotContain("name=\"IdempotencyKey\"",deniedHtml);
            Assert.Equal(2,backend.Commands.Count);
        }
        finally{await web.StopAsync();}
    }
}
