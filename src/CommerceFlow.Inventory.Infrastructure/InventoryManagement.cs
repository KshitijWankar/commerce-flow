using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Inventory.Application;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Inventory.Infrastructure;

public sealed class InventoryManagement(IDbContextFactory<InventoryDbContext> factory,TimeProvider clock):IInventoryManagement
{
    private static StockStatusDto View(InventoryDbContext db,InventoryItem stock,DateTimeOffset now)=>new(stock.VariantId,stock.Available,stock.Reserved,stock.Sold,Convert.ToBase64String(db.Entry(stock).Property<byte[]>("RowVersion").CurrentValue!),now,stock.LowStockThreshold);
    public async Task<IReadOnlyList<StockStatusDto>> ListAsync(CancellationToken ct=default)
    {
        await using var db=await factory.CreateDbContextAsync(ct);var stock=await db.Stock.OrderBy(x=>x.VariantId).Take(100).ToListAsync(ct);
        return stock.Select(x=>View(db,x,clock.GetUtcNow())).ToArray();
    }
    public async Task<IReadOnlyList<StockMovementDto>> MovementsAsync(Guid variant,CancellationToken ct=default)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await(from s in db.Stock join m in db.Movements on s.Id equals m.InventoryItemId where s.VariantId==variant orderby m.OccurredAtUtc descending,m.Id
            select new StockMovementDto(m.Id,variant,m.OrderId,m.Kind.ToString(),m.AvailableDelta,m.ReservedDelta,m.SoldDelta,m.Reason,m.ActorId,m.OccurredAtUtc)).Take(100).ToListAsync(ct);
    }
    public async Task<StockStatusDto?> FindAsync(Guid variant,CancellationToken ct=default)
    {
        await using var db=await factory.CreateDbContextAsync(ct);var stock=await db.Stock.SingleOrDefaultAsync(x=>x.VariantId==variant,ct);
        return stock is null?null:View(db,stock,clock.GetUtcNow());
    }
    public async Task<StockStatusDto> AdjustAsync(Guid variant,StockAdjustmentRequest request,CancellationToken ct=default)
    {
        if(variant==Guid.Empty||request.OperationId==Guid.Empty||request.ActorId==Guid.Empty||string.IsNullOrWhiteSpace(request.Reason)||request.Reason.Length>256)
            throw new ArgumentException("Adjustment requires identities and a bounded reason.");
        await using var db=await factory.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        await MessageSchema.Lock(db,$"adjustment:{request.OperationId:N}",ct);await MessageSchema.Lock(db,$"stock:{variant:N}",ct);
        var hash=MessageSchema.Hash(JsonSerializer.Serialize(new{variant,request}));
        var receipt=await db.Set<BusinessReceipt>().SingleOrDefaultAsync(x=>x.Id==request.OperationId,ct);
        if(receipt is not null)
        {
            if(receipt.CustomerId!=request.ActorId||receipt.Hash!=hash)throw new ArgumentException("Adjustment identity/content conflict.");
            return JsonSerializer.Deserialize<StockStatusDto>(receipt.Response)!;
        }
        var stock=await db.Stock.Include(x=>x.Movements).SingleOrDefaultAsync(x=>x.VariantId==variant,ct);
        if(stock is null)throw new InvalidOperationException("Variant provisioning is pending; reload inventory.");
        if(request.Version!=Convert.ToBase64String(db.Entry(stock).Property<byte[]>("RowVersion").CurrentValue!))
            throw new InvalidOperationException("Stock version changed; reload.");
        if(request.Delta==0&&request.LowStockThreshold is null)throw new ArgumentException("Supply a stock or threshold change.");
        if(request.Delta!=0)stock.Adjust(request.Delta,request.Reason,request.ActorId,clock.GetUtcNow());
        if(request.LowStockThreshold is {} threshold)stock.SetLowStockThreshold(threshold);
        await db.SaveChangesAsync(ct);InventoryEvents.Changed(db,[stock],request.OperationId,Guid.Empty,clock.GetUtcNow());var result=View(db,stock,clock.GetUtcNow());
        db.Add(new BusinessReceipt{Id=request.OperationId,CustomerId=request.ActorId,OrderId=variant,Action="StockAdjustment",Hash=hash,Response=JsonSerializer.Serialize(result)});
        db.Add(new MessageAudit{MessageId=request.OperationId,OrderId=variant,Action="StockAdjustment",Actor=request.ActorId.ToString("N"),AtUtc=clock.GetUtcNow()});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return result;
    }
}
