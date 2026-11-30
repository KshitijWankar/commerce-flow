using Microsoft.Extensions.Logging;
using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Inventory.Infrastructure;

public sealed class InventoryConsumer(TimeProvider clock):ICommerceConsumer<InventoryDbContext>
{
    public string Name=>"inventory";
    public async Task ApplyAsync(InventoryDbContext db,CommerceMessage message,CancellationToken ct)
    {
        if(message.Kind==WorkKind.ProvisionInventory)
        {
            var id=message.Lines.Single().VariantId;await MessageSchema.Lock(db,$"stock:{id:N}",ct);
            var receiptId=CommerceMessage.Identity($"provision-receipt:{id:N}");
            var receipt=await db.Set<BusinessReceipt>().SingleOrDefaultAsync(x=>x.Id==receiptId,ct);
            if(receipt is not null){if(receipt.Hash!=message.BusinessHash())throw new ArgumentException("Provisioning identity/content conflict.");return;}
            if(await db.Stock.AnyAsync(x=>x.VariantId==id,ct))throw new ArgumentException("Variant has a different provisioning authority.");
            db.Add(new BusinessReceipt{Id=receiptId,OrderId=id,CustomerId=message.InitiatorId!.Value,Action="ProvisionInventory",Hash=message.BusinessHash(),Response="{}"});
            var stock=new InventoryItem(CommerceMessage.Identity($"stock:{id:N}"),id,message.InitialStock,clock.GetUtcNow());db.Add(stock);
            await db.SaveChangesAsync(ct);InventoryEvents.Changed(db,[stock],message.MessageId,Guid.Empty,clock.GetUtcNow());
            db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=id,Actor=message.InitiatorId!.Value.ToString("N"),Action="StockProvisioned",AtUtc=clock.GetUtcNow()});return;
        }
        if(message.Kind is not (WorkKind.ReserveInventory or WorkKind.CommitInventory or WorkKind.CancelInventory))throw new ArgumentException("Wrong inventory command.");
        var replay=await MessageSchema.Replay(db,message,ct);
        if(replay is not null){await MessageSchema.QueueAsync(db,replay,clock.GetUtcNow(),ct);return;}
        var fence=await db.Fences.SingleOrDefaultAsync(x=>x.OrderId==message.OrderId,ct);
        if(fence is null)
        {fence=new(){OrderId=message.OrderId,CustomerId=message.CustomerId,Agreement=message.AgreementHash(),ExpiresAtUtc=message.ExpiresAtUtc,Envelope=MessageSchema.Serialize(message)};db.Add(fence);}
        if(fence.CustomerId!=message.CustomerId||fence.Agreement!=message.AgreementHash())throw new ArgumentException("Inventory ownership/content mismatch.");
        var stocks=new Dictionary<Guid,InventoryItem>();
        foreach(var line in message.Lines.OrderBy(x=>x.VariantId))
        {
            await MessageSchema.Lock(db,$"stock:{line.VariantId:N}",ct);
            var stock=await db.Stock.Include(x=>x.Movements).SingleOrDefaultAsync(x=>x.VariantId==line.VariantId,ct);
            if(stock is not null)stocks.Add(line.VariantId,stock);
        }
        var reservations=await db.Reservations.Where(x=>x.OrderId==message.OrderId).ToListAsync(ct);
        var now=clock.GetUtcNow();WorkKind result;
        if(message.Kind==WorkKind.ReserveInventory)
        {
            if(fence.State=="None"&&now<message.ExpiresAtUtc&&message.Lines.All(x=>stocks.TryGetValue(x.VariantId,out var s)&&s.Available>=x.Quantity))
            {
                foreach(var line in message.Lines)
                    db.Add(stocks[line.VariantId].Reserve(CommerceMessage.Identity($"reservation:{message.OrderId:N}:{line.VariantId:N}"),message.OrderId,line.Quantity,now,message.ExpiresAtUtc-now));
                fence.State="Reserved";
            }
            else if(fence.State=="None")fence.State="Rejected";
            result=fence.State=="Reserved"?WorkKind.InventoryReserved:WorkKind.InventoryRejected;
        }
        else if(message.Kind==WorkKind.CommitInventory)
        {
            if(fence.State=="Reserved"&&now<message.ExpiresAtUtc&&reservations.Count==message.Lines.Count)
            {foreach(var r in reservations)r.Capture(stocks.Values.Single(x=>x.Id==r.InventoryItemId),now);fence.State="Captured";}
            result=fence.State=="Captured"?WorkKind.InventoryCommitted:WorkKind.InventoryRejected;
        }
        else
        {
            foreach(var r in reservations)
            {
                var stock=stocks.Values.Single(x=>x.Id==r.InventoryItemId);
                if(r.Status==ReservationStatus.Captured)r.ReturnCaptured(stock,message.InitiatorId??message.CustomerId,"Saga compensation",now);
                else if(r.Status==ReservationStatus.Active)r.Release(stock,now);
            }
            fence.State="Cancelled";result=WorkKind.InventoryCancelled;
        }
        await db.SaveChangesAsync(ct);
        InventoryEvents.Changed(db,stocks.Values,message.MessageId,message.OrderId,now);
        db.Add(new MessageAudit{MessageId=message.MessageId,OrderId=message.OrderId,Actor=(message.InitiatorId??message.CustomerId).ToString("N"),Action=message.Kind.ToString(),AtUtc=now});
        var reply=message.Reply(result);MessageSchema.Receipt(db,message,reply);await MessageSchema.QueueAsync(db,reply,now,ct);
    }
    public static async Task<int> ExpireAsync(IDbContextFactory<InventoryDbContext> factory,TimeProvider clock,CancellationToken ct=default,ILogger? logger=null)
    {
        await using var candidates=await factory.CreateDbContextAsync(ct);
        var ids=await candidates.Fences.Where(x=>x.State=="Reserved"&&x.ExpiresAtUtc<=clock.GetUtcNow()).OrderBy(x=>x.ExpiresAtUtc).Select(x=>x.OrderId).Take(20).ToListAsync(ct);
        var done=0;
        foreach(var id in ids)
        {
            try
            {
            await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
            await MessageSchema.Lock(db,$"order:{id:N}",ct);
            var f=await db.Fences.SingleAsync(x=>x.OrderId==id,ct);if(f.State!="Reserved")continue;
            var reservations=await db.Reservations.Where(x=>x.OrderId==id).OrderBy(x=>x.InventoryItemId).ToListAsync(ct);
            var stockIds=reservations.Select(x=>x.InventoryItemId).ToArray();
            var variants=await db.Stock.Where(x=>stockIds.Contains(x.Id)).OrderBy(x=>x.VariantId).Select(x=>x.VariantId).ToListAsync(ct);
            foreach(var v in variants.Order())await MessageSchema.Lock(db,$"stock:{v:N}",ct);
            var stocks=await db.Stock.Where(x=>stockIds.Contains(x.Id)).Include(x=>x.Movements).ToDictionaryAsync(x=>x.Id,ct);
            foreach(var r in reservations)r.Expire(stocks[r.InventoryItemId],clock.GetUtcNow());
            f.State="Cancelled";await db.SaveChangesAsync(ct);InventoryEvents.Changed(db,stocks.Values,id,id,clock.GetUtcNow());var original=JsonSerializer.Deserialize<CommerceMessage>(f.Envelope)!;
            await MessageSchema.QueueAsync(db,original.Reply(WorkKind.InventoryRejected) with {MessageId=CommerceMessage.Identity($"expired:{id:N}")},clock.GetUtcNow(),ct);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);done++;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception e){logger?.LogError(e,"Reservation expiration deferred order {OrderId}; its transaction was rolled back.",id);}
        }
        return done;
    }
}
