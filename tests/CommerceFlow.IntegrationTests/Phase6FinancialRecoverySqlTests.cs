using System.Net;
using System.Text;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
public sealed partial class Phase6ReplayHttpSqlTests
{
    private sealed class LoseCommittedResponse(string suffix) : DelegatingHandler(new HttpClientHandler())
    {
        public bool Lost {get;private set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var response=await base.SendAsync(request,ct);
            if(!Lost && request.Method==HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith(suffix,StringComparison.Ordinal) && response.IsSuccessStatusCode)
            {
                Lost=true;response.Dispose();throw new HttpRequestException("Test transport discarded a committed response.");
            }
            return response;
        }
    }
    [Theory]
    [InlineData("payment")]
    [InlineData("settle")]
    [InlineData("cancel")]
    [InlineData("refund")]
    public async Task Real_mvc_recovers_a_lost_committed_financial_response_with_exact_original_receipt(string operation)
    {
        await using var api=await Start();await Seed(api);
        var suffix=operation=="settle"?"/payment/settle":"/"+operation;
        var loss=new LoseCommittedResponse(suffix);
        using var apiAddress=Client(api);
        await using var web=CommerceFlow.Web.WebHost.Build(["--environment","Development","--CommerceApi:BaseUrl",apiAddress.BaseAddress!.ToString(),"--Logging:EventLog:LogLevel:Default","None"],
            services=>{services.AddDataProtection().UseEphemeralDataProtectionProvider();services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(()=>loss);});
        web.Urls.Add("http://127.0.0.1:0");await web.StartAsync();
        try
        {
            using var buyer=new CommerceBrowser(new(Assert.Single(web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)));
            await buyer.RegisterAndLogin();
            using(var add=await buyer.Submit(await buyer.Page("/Account"),"/Store/Add",
                new(){["variantId"]="30000000-0000-0000-0000-000000000001",["quantity"]="1"})) Assert.Equal(HttpStatusCode.Redirect,add.StatusCode);
            var checkout=await buyer.Page("/Store/Checkout");
            var checkoutFields=new Dictionary<string,string>{
                ["IdempotencyKey"]=CommerceBrowser.Field(checkout,"IdempotencyKey"),
                ["CartVersion"]=CommerceBrowser.Field(checkout,"CartVersion"),["Quote"]=CommerceBrowser.Field(checkout,"Quote"),
                ["Shipping.Recipient"]="Loss recovery",["Shipping.Line1"]="12 Test Road",["Shipping.City"]="Pune",
                ["Shipping.Region"]="MH",["Shipping.PostalCode"]="411001",["Shipping.CountryCode"]="IN"};
            Guid id;
            using(var placed=await buyer.Submit(checkout,"/Store/Checkout",checkoutFields))
            {Assert.Equal(HttpStatusCode.Redirect,placed.StatusCode);id=Guid.Parse(placed.Headers.Location!.ToString().Split('/').Last());}
            if(operation is "refund" or "settle")
            {
                using var prepared=await buyer.Submit(await buyer.Page("/Store/Order/"+id),"/Store/Payment",
                    new(){["id"]=id.ToString(),["IdempotencyKey"]=Guid.NewGuid().ToString("N"),["Outcome"]=operation=="settle"?"Pending":"Success",["settle"]="false"});
                Assert.Equal(HttpStatusCode.Redirect,prepared.StatusCode);
            }
            var page=await buyer.Page("/Store/Order/"+id);var financial=CommerceBrowser.Form(page,operation is "payment" or "settle"?"Payment":"Cancel");
            var fields=new Dictionary<string,string>{["id"]=id.ToString(),["IdempotencyKey"]=CommerceBrowser.Field(financial,"IdempotencyKey"),
                ["Outcome"]="Success",["settle"]=(operation=="settle").ToString(),["refund"]=(operation=="refund").ToString(),["Reason"]="Keep original request"};
            var path=operation is "payment" or "settle"?"/Store/Payment":"/Store/Cancel";string retry;
            using(var failed=await buyer.Submit(financial,path,new(fields)))
            {Assert.Equal(HttpStatusCode.ServiceUnavailable,failed.StatusCode);retry=await failed.Content.ReadAsStringAsync();}
            Assert.True(loss.Lost);Assert.Equal(fields["IdempotencyKey"],CommerceBrowser.Field(retry,"IdempotencyKey"));
            await using var db=fixture.CreateDbContext();
            var count=await db.Movements.CountAsync(x=>x.OrderId==id);
            using(var recovered=await buyer.Submit(retry,path,new(fields))) Assert.Equal(HttpStatusCode.Redirect,recovered.StatusCode);
            Assert.Equal(count,await db.Movements.CountAsync(x=>x.OrderId==id));
            var receiptOperation=operation=="payment"?"pay":operation;
            Assert.Equal(1,await db.CommerceOperations.CountAsync(x=>x.OrderId==id&&x.Operation==receiptOperation));
            Assert.Equal(operation=="refund"?1:0,await db.Refunds.CountAsync(x=>x.OrderId==id));
            Assert.Contains(operation=="refund"?"Refunded":operation=="cancel"?"Cancelled":"Confirmed",await buyer.Page("/Store/Order/"+id));
        }
        finally{await web.StopAsync();}
    }
}
