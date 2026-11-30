using Microsoft.Extensions.Configuration;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Infrastructure.Distributed;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Messaging;
using CommerceFlow.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.IntegrationTests;

public sealed class DistributedOwnershipModelTests
{
    [Fact]public void Distributed_service_configuration_rejects_shared_keys_and_plaintext_HTTP()
    {
        var values=new Dictionary<string,string?>{
            ["Services:inventory:BaseUrl"]="https://localhost:18845/",["Services:payments:BaseUrl"]="https://localhost:18846/",
            ["Services:inventory:SigningKey"]=NotificationTestSupport.Key(),["Services:payments:SigningKey"]=NotificationTestSupport.Key(),["Jwt:SigningKey"]=NotificationTestSupport.Key()
        };
        IConfiguration Config()=>new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        OwnedCommerceServices.ValidateConfiguration(Config());
        values["Services:inventory:SigningKey"]=values["Jwt:SigningKey"];
        Assert.Throws<InvalidOperationException>(()=>OwnedCommerceServices.ValidateConfiguration(Config()));
        values["Services:inventory:SigningKey"]=NotificationTestSupport.Key();values["Services:payments:SigningKey"]=values["Services:inventory:SigningKey"];
        Assert.Throws<InvalidOperationException>(()=>OwnedCommerceServices.ValidateConfiguration(Config()));
        values["Services:payments:SigningKey"]=NotificationTestSupport.Key();values["Services:inventory:BaseUrl"]="http://localhost:18845/";
        Assert.Throws<InvalidOperationException>(()=>OwnedCommerceServices.ValidateConfiguration(Config()));
    }
    [Fact]
    public void Independent_contexts_own_only_their_business_tables_and_local_messaging()
    {
        using var core=new CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext(new DbContextOptionsBuilder<CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext>().UseSqlServer("Server=localhost;Database=CommerceFlowDistributedModel").Options);
        Assert.Equal(0,new DistributedProfileMarker().Id);
        Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAdd,core.Model.FindEntityType(typeof(DistributedProfileMarker))!.FindProperty(nameof(DistributedProfileMarker.Id))!.ValueGenerated);
        var operationLength=core.Model.FindEntityType(typeof(CommerceFlow.Infrastructure.Commerce.CommerceOperation))!.FindProperty("Operation")!.GetMaxLength();
        Assert.Equal(32,operationLength);
        Assert.All(new[]{"DistributedCheckout","DistributedPay","DistributedSettle","DistributedCancel","DistributedRefund"},name=>Assert.True(name.Length<=operationLength));
        using var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer("Server=localhost;Database=CommerceFlowInventoryModel").Options);
        using var payments = new PaymentsDbContext(new DbContextOptionsBuilder<PaymentsDbContext>().UseSqlServer("Server=localhost;Database=CommerceFlowPaymentsModel").Options);
        Assert.All(inventory.Model.GetEntityTypes(), x => Assert.Contains(x.GetSchema(), new[] { "inventory", "messaging" }));
        Assert.All(payments.Model.GetEntityTypes(), x => Assert.Contains(x.GetSchema(), new[] { "payments", "messaging" }));
        Assert.DoesNotContain(inventory.Model.GetEntityTypes(), x => x.ClrType.Namespace?.Contains("Ordering", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(payments.Model.GetEntityTypes(), x => x.ClrType.Namespace?.Contains("Inventory", StringComparison.Ordinal) == true);
        Assert.All(inventory.Model.GetEntityTypes().SelectMany(x => x.GetForeignKeys()), x => Assert.Contains(x.PrincipalEntityType.GetSchema(), new[] { "inventory", "messaging" }));
    }
    [Theory]
    [InlineData("inventory")]
    [InlineData("payments")]
    public void Service_layer_references_do_not_include_commerce_persistence(string owner)
    {
        var assembly = owner == "inventory" ? typeof(InventoryDbContext).Assembly : typeof(PaymentsDbContext).Assembly;
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), x => x.Name is "CommerceFlow.Infrastructure" or "CommerceFlow.API");
    }
    [Fact]
    public void Contracts_reject_a_changed_producer_and_preserve_logical_agreement_across_transport_retries()
    {
        var now = DateTimeOffset.UtcNow; var first = new CommerceMessage(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ordering", WorkKind.ReserveInventory, 12, "INR", [new(Guid.NewGuid(), 1)], "Success", now, now.AddMinutes(10));
        var completed=first with{Producer="payments",Kind=WorkKind.PaymentCompleted,Amount=0,Money=new("None",0,0,"0000000000000001")};
        Assert.Throws<ArgumentException>(()=>completed.Validate());
        (completed with{Money=new("Captured",0,0,"0000000000000001")}).Validate();
        Assert.Throws<ArgumentException>(()=>(completed with{Kind=WorkKind.PaymentCancelled,Money=new("Authorized",0,0,"0000000000000001")}).Validate());
        (completed with{Kind=WorkKind.PaymentCancelled,Money=new("Refunded",0,0,"0000000000000001")}).Validate();
        Assert.Throws<ArgumentException>(()=>(completed with{Amount=1,Money=new("Captured",0,0,"0000000000000001")}).Validate());
        Assert.Throws<ArgumentException>(()=>(completed with{Amount=1,Money=new("Captured",1,0.001m,"0000000000000001")}).Validate());
        Assert.Throws<ArgumentException>(()=>(completed with{Kind=WorkKind.PaymentCancelled,Amount=2,Money=new("Refunded",1,1,"0000000000000001")}).Validate());
        first.Validate(); var copy = first with { MessageId = Guid.NewGuid() }; Assert.Equal(first.BusinessHash(), copy.BusinessHash());
        Assert.Throws<ArgumentException>(() => (first with { Producer = "payments" }).Validate());
        Assert.NotEqual(first.BusinessHash(), (first with { Amount = 13 }).BusinessHash());
        Assert.Throws<ArgumentException>(() => (first with { Lines = [new(first.Lines[0].VariantId, 0)] }).Validate());
    }
}
