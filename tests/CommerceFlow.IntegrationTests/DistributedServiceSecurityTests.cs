using System.Net;
using CommerceFlow.Inventory.API;
using CommerceFlow.Messaging;
using CommerceFlow.Payments.API;
using Microsoft.AspNetCore.Builder;
namespace CommerceFlow.IntegrationTests;

public sealed class DistributedServiceSecurityTests
{
    [Theory]
    [InlineData("inventory", false, false)]
    [InlineData("inventory", true, false)]
    [InlineData("inventory", true, true)]
    [InlineData("payments", false, false)]
    [InlineData("payments", true, false)]
    [InlineData("payments", true, true)]
    public async Task Service_operations_reject_anonymous_wrong_audience_and_wrong_scope_before_SQL(string owner, bool authenticated, bool wrongScope)
    {
        var key = NotificationTestSupport.Key();
        var args = new[]{"--environment","Development","--Messaging:Enabled","false",$"--Services:{owner}:SigningKey",key,$"--ConnectionStrings:{(owner=="inventory"?"Inventory":"Payments")}",
            $"Server=(localdb)\\MSSQLLocalDB;Database=CommerceFlow{(owner=="inventory"?"Inventory":"Payments")}SecurityTests;Integrated Security=true","--Logging:EventLog:LogLevel:Default","None"};
        await using var host = owner == "inventory" ? InventoryHost.Build(args) : PaymentsHost.Build(args); host.Urls.Add("http://127.0.0.1:0"); await host.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = NotificationTestSupport.Address(host) };
            if (authenticated) client.DefaultRequestHeaders.Authorization = new("Bearer", ServiceSecurity.Token(key, wrongScope ? owner : owner == "inventory" ? "payments" : "inventory", wrongScope ? "write" : "read"));
            using var response = await client.GetAsync($"/internal/v1/{owner}/{Guid.NewGuid()}");
            Assert.Equal(authenticated && wrongScope ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.DoesNotContain("SigningKey", await response.Content.ReadAsStringAsync());
        }
        finally { await host.StopAsync(); }
    }
    [Fact]
    public void Owner_configuration_refuses_the_commerce_and_other_service_databases()
    {
        Assert.Throws<InvalidOperationException>(() => CommerceFlow.Inventory.Infrastructure.InventoryDatabase.Validate("Server=localhost;Database=CommerceFlow"));
        Assert.Throws<InvalidOperationException>(() => CommerceFlow.Payments.Infrastructure.PaymentsDatabase.Validate("Server=localhost;Database=CommerceFlowInventory"));
        Assert.Throws<InvalidOperationException>(() => CommerceFlow.Infrastructure.Distributed.DistributedSchema.Validate("Server=localhost;Database=CommerceFlow"));
    }
}
