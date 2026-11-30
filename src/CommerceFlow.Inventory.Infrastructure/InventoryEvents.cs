using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Messaging;
namespace CommerceFlow.Inventory.Infrastructure;
public static class InventoryEvents
{
    public static void Changed(InventoryDbContext db,IEnumerable<InventoryItem> stock,Guid operation,Guid order,DateTimeOffset now)
    {
        var snapshot=stock.Select(x=>new StockSnapshot(x.VariantId,x.Available,x.Reserved,x.Sold,Convert.ToHexString(db.Entry(x).Property<byte[]>("RowVersion").CurrentValue!))).OrderBy(x=>x.VariantId).ToArray();
        if(snapshot.Length==0)return;
        var identity=CommerceMessage.Identity("stock-event:"+operation.ToString("N")+":"+string.Join(':',snapshot.Select(x=>x.VariantId.ToString("N")+x.Revision)));
        MessageSchema.Enqueue(db,new(identity,order,Guid.Empty,operation,operation,"inventory",WorkKind.InventoryChanged,0,"INR",[],"Success",now,now.AddMinutes(10),Stock:snapshot),now);
    }
}
