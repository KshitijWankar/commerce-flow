using System.Net;
using System.Net.Http.Json;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Catalog;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
public sealed class AdminEditorHttpTests
{
    private static readonly Guid Id=Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private sealed class Backend : HttpMessageHandler
    {
        public List<(string Method,string Path,string Body)> Writes { get; }=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var path=request.RequestUri!.AbsolutePath;
            if(path=="/api/v1/auth/register") return new(HttpStatusCode.Created);
            if(path=="/api/v1/auth/login") return new(HttpStatusCode.OK) { Content=JsonContent.Create(new AccessTokenDto("editor-test-token",DateTimeOffset.UtcNow.AddMinutes(5))) };
            Assert.Equal("editor-test-token",request.Headers.Authorization?.Parameter);
            if(path=="/api/v1/accounts/me") return new(HttpStatusCode.OK) { Content=JsonContent.Create(new AccountDto(Id,"editor@example.test",[CommerceRoles.Administrator])) };
            if(request.Method!=HttpMethod.Get) { Writes.Add((request.Method.Method,path,await request.Content!.ReadAsStringAsync(ct)));return new(HttpStatusCode.NoContent); }
            object value=path switch {
                "/api/v1/catalog/categories"=>new[]{new CatalogCategoryDto(Id,"Category","category")},
                _ when path.Contains("/inventory/",StringComparison.Ordinal)=>new ManagedInventoryDto(Id,Id,5,0,0,2,"AAAAAAAAAAA="),
                _ when path.Contains("/customers/",StringComparison.Ordinal)=>new CustomerDetailDto(Id,"buyer@example.test",true,"stamp"),
                _ when path.Contains("/categories/",StringComparison.Ordinal)=>new ManagedCategoryDto(Id,"Category","category","AAAAAAAAAAA="),
                _=>new ManagedProductDto(Id,Id,"Product","product","Description",false,"AAAAAAAAAAA=",[new(Id,"SKU","Variant",42.50m,false,"AAAAAAAAAAA=")])
            };
            return new(HttpStatusCode.OK) { Content=JsonContent.Create(value,value.GetType()) };
        }
    }
    [Theory]
    [InlineData("CreateCategory","CreateCategory","POST","categories")]
    [InlineData("Category","Category","PUT","categories")]
    [InlineData("Category","DeleteCategory","DELETE","categories")]
    [InlineData("CreateProduct","CreateProduct","POST","products")]
    [InlineData("Product","Product","PUT","products")]
    [InlineData("Product","RetireProduct","DELETE","products")]
    [InlineData("Product","CreateVariant","POST","variants")]
    [InlineData("Product","EditVariant","PUT","variants")]
    [InlineData("Product","RetireVariant","DELETE","variants")]
    [InlineData("Stock","Receive","POST","receipts")]
    [InlineData("Stock","Adjust","POST","adjustments")]
    [InlineData("Stock","Threshold","PUT","threshold")]
    [InlineData("Customer","Customer","PUT","state")]
    public async Task Editing_forms_render_with_csrf_and_forward_validated_commands(string page,string action,string method,string suffix)
    {
        var backend=new Backend();
        await using var app=CommerceFlow.Web.WebHost.Build(["--environment","Development","--Logging:EventLog:LogLevel:Default","None"],
            services=> { services.AddDataProtection().UseEphemeralDataProtectionProvider();services.AddHttpClient<CatalogClient>().ConfigurePrimaryHttpMessageHandler(()=>backend); });
        app.Urls.Add("http://127.0.0.1:0");await app.StartAsync();
        try
        {
            using var browser=new CommerceBrowser(new Uri(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses)));
            await browser.RegisterAndLogin();
            var html=await browser.Page("/AdminManage/"+page+"/"+Id);
            var fields=new Dictionary<string,string> {
                ["Name"]="Updated",["Slug"]="updated",["Description"]="Updated details",["CategoryId"]=Id.ToString(),
                ["Sku"]="NEW-SKU",["Price"]="12.50",["InitialStock"]="3",["Version"]="AAAAAAAAAAA=",["ProductVersion"]="AAAAAAAAAAA=",
                ["Quantity"]="2",["Delta"]="-1",["Threshold"]="2",["Reason"]="Stock count",["Active"]="false"
            };
            if(page=="Customer") fields["Version"]="stamp";
            using var response=await browser.Submit(html,"/AdminManage/"+action+"/"+Id+"?variantId="+Id,fields);
            Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
            var write=Assert.Single(backend.Writes);
            Assert.Equal(method,write.Method);Assert.Contains(suffix,write.Path);
            Assert.DoesNotContain("editor-test-token",write.Body);
            Assert.DoesNotContain("__RequestVerificationToken",write.Body);
        }
        finally { await app.StopAsync(); }
    }
}

