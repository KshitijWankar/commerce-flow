using System.Xml.Linq;
using CommerceFlow.Notifications.Infrastructure;
using CommerceFlow.Notifications.Worker;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;
public sealed class NotificationArchitectureTests
{
    [Theory]
    [InlineData("Domain","")]
    [InlineData("Application","CommerceFlow.Notifications.Domain,CommerceFlow.Contracts")]
    [InlineData("Infrastructure","CommerceFlow.Notifications.Application")]
    [InlineData("Worker","CommerceFlow.Notifications.Infrastructure")]
    public void Extracted_service_projects_have_no_commerce_database_or_identity_implementation_dependency(string layer,string allowed)
    {
        var root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"CommerceFlow.sln")))root=root.Parent;
        Assert.NotNull(root);
        var project=XDocument.Load(Path.Combine(root.FullName,"src","CommerceFlow.Notifications."+layer,"CommerceFlow.Notifications."+layer+".csproj"));
        var dependencies=project.Descendants("ProjectReference").Select(x=>Path.GetFileNameWithoutExtension(x.Attribute("Include")!.Value)).ToArray();
        // Keep the accepted theory identity; only the approved business-free host leaf is added.
        var permitted=allowed.Split(',',StringSplitOptions.RemoveEmptyEntries).ToList();
        if(layer=="Worker")
        {
            permitted.Add("CommerceFlow.ServiceDefaults");
            var leaf=XDocument.Load(Path.Combine(root.FullName,"src","CommerceFlow.ServiceDefaults","CommerceFlow.ServiceDefaults.csproj"));
            Assert.Empty(leaf.Descendants("ProjectReference"));
        }
        Assert.All(dependencies,x=>Assert.Contains(x,permitted));
        if(layer=="Domain"){Assert.Empty(project.Descendants("PackageReference"));Assert.Empty(dependencies);}
    }
    [Fact] public async Task Notification_host_registers_only_its_owned_database_and_is_an_independent_host()
    {
        await using var host=NotificationHost.Build(["--environment","Development","--Notifications:SigningKey",NotificationTestSupport.Key(),
            "--Notifications:EnableWorker","false","--ConnectionStrings:Notifications",@"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotificationsArchitecture;Integrated Security=true"],
            services=>services.AddDataProtection().UseEphemeralDataProtectionProvider());
        await using var scope=host.Services.CreateAsyncScope();
        Assert.NotNull(scope.ServiceProvider.GetService<Microsoft.EntityFrameworkCore.IDbContextFactory<NotificationDbContext>>());
        Assert.Null(scope.ServiceProvider.GetService<Microsoft.EntityFrameworkCore.IDbContextFactory<CommerceFlowDbContext>>());
        Assert.Null(scope.ServiceProvider.GetService<CommerceFlowDbContext>());
        // The commerce host must not accidentally discover the private service
        // controller merely because the test assembly references both hosts.
        await using var api=CommerceFlow.API.ApiHost.Build(["--environment","Development","--Jwt:SigningKey",NotificationTestSupport.Key(),
            "--Notifications:DeliveryProfile","Local","--Commerce:EnableExpiryWorker","false","--Logging:EventLog:LogLevel:Default","None"]);
        api.Urls.Add("http://127.0.0.1:0");await api.StartAsync();
        try
        {
            using var client=new HttpClient {BaseAddress=NotificationTestSupport.Address(api)};
            using var response=await client.PostAsync("/internal/v1/deliveries",new StringContent("{}",System.Text.Encoding.UTF8,"application/json"));
            Assert.Equal(System.Net.HttpStatusCode.NotFound,response.StatusCode);
        }
        finally{await api.StopAsync();}
        // Exercise the same real TLS fixture as remote SQL recovery, independently
        // of LocalDB, so certificate failures cannot masquerade as delivery loss.
        using var cert=NotificationTestSupport.Certificate();
        host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>>()
            .Value.ConfigureHttpsDefaults(https=>https.ServerCertificate=cert);
        host.Urls.Add("https://127.0.0.1:0");
        await host.StartAsync();
        try
        {
            using var handler=new HttpClientHandler {
                ServerCertificateCustomValidationCallback=(_,actual,_,_)=>actual is not null&&actual.RawData.SequenceEqual(cert.RawData)
            };
            using var client=new HttpClient(handler){BaseAddress=NotificationTestSupport.Address(host)};
            using var response=await client.GetAsync("/health/live");
            Assert.Equal(System.Net.HttpStatusCode.OK,response.StatusCode);
        }
        finally{await host.StopAsync();}
    }
}

