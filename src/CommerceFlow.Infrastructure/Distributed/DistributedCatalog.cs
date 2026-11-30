using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Distributed;
public sealed class StockAvailability { public Guid VariantId {get;set;} public int? Available {get;set;} }
public static class DistributedCatalog
{
    public static IQueryable<StockAvailability> Availability(CommerceFlowDbContext db,bool distributed)=>distributed
        ?db.Set<InventoryProjection>().Select(x=>new StockAvailability{VariantId=x.VariantId,Available=x.Available})
        :db.InventoryItems.Select(x=>new StockAvailability{VariantId=x.VariantId,Available=x.Available});
    public static async Task ProvisionAsync(CommerceFlowDbContext db,Guid variant,int stock,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        var id=CommerceMessage.Identity($"provision:{variant:N}");
        if(await db.Set<OutgoingMessage>().AnyAsync(x=>x.Id==id,ct))return;
        MessageSchema.Enqueue(db,new(id,Guid.Empty,Guid.Empty,variant,variant,"ordering",WorkKind.ProvisionInventory,0,"INR",
            [new(variant,1)],"Success",now,now.AddMinutes(10),InitialStock:stock,InitiatorId:actor),now);
    }
}
