using CommerceFlow.Infrastructure.Identity;
using System.Data;
using CommerceFlow.Application.Administration;
using CommerceFlow.Contracts.Administration;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.Infrastructure.Administration;
public sealed class SqlAdministrationQueries(IDbContextFactory<CommerceFlowDbContext> factory,TimeProvider clock) : IAdministrationQueries
{
    private const int Size=24;
    private static int Offset(int page) => page is >=1 and <=10000 ? (page-1)*Size : throw new ArgumentOutOfRangeException(nameof(page));
    private static IQueryable<CommerceUser> Customers(CommerceFlowDbContext db) =>
        from u in db.Users.AsNoTracking() join ur in db.UserRoles on u.Id equals ur.UserId
        join role in db.Roles on ur.RoleId equals role.Id where role.Name==CommerceRoles.Customer
        select u;

    public async Task<AdminHealthDto> HealthAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        var connected=await db.Database.CanConnectAsync(ct);
        return new(connected,connected && !(await db.Database.GetPendingMigrationsAsync(ct)).Any(),clock.GetUtcNow());
    }
    public async Task<DashboardDto> DashboardAsync(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        // A consistent point-in-time set of totals; no lazy or cross-request partial dashboard.
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var now=clock.GetUtcNow();
        var start=new DateTimeOffset(now.Year,now.Month,1,0,0,0,TimeSpan.Zero).AddMonths(-5);
        var payments=db.Payments.AsNoTracking().Where(x=>x.State==PaymentState.Succeeded);
        var captured=await payments.SumAsync(x=>(decimal?)x.Amount,ct) ?? 0;
        var refunded=await db.Refunds.SumAsync(x=>(decimal?)x.Amount,ct) ?? 0;
        var orderCount=await db.Orders.CountAsync(ct);
        var customers=await Customers(db).CountAsync(ct);
        var low=await (from s in db.InventoryItems join v in db.Variants on s.VariantId equals v.Id
            join p in db.Products on v.ProductId equals p.Id where !p.IsDeleted && !v.IsDeleted && s.Available<=s.LowStockThreshold select s.Id).CountAsync(ct);
        var groups=await db.Orders.GroupBy(x=>x.Status).Select(x=>new { Status=x.Key, Count=x.Count() }).ToListAsync(ct);
        var receipts=await payments.Where(x=>x.CompletedAtUtc>=start && x.CompletedAtUtc<=now)
            .GroupBy(x=>new { x.CompletedAtUtc!.Value.Year,x.CompletedAtUtc.Value.Month })
            .Select(x=>new { x.Key.Year,x.Key.Month,Amount=x.Sum(p=>p.Amount) }).ToListAsync(ct);
        var returns=await db.Refunds.Where(x=>x.CreatedAtUtc>=start && x.CreatedAtUtc<=now)
            .GroupBy(x=>new { x.CreatedAtUtc.Year,x.CreatedAtUtc.Month })
            .Select(x=>new { x.Key.Year,x.Key.Month,Amount=x.Sum(p=>p.Amount) }).ToListAsync(ct);
        var months=Enumerable.Range(0,6).Select(i=>start.AddMonths(i)).Select(date=>new SalesMonthDto(date.Year,date.Month,
            receipts.SingleOrDefault(x=>x.Year==date.Year && x.Month==date.Month)?.Amount ?? 0,
            returns.SingleOrDefault(x=>x.Year==date.Year && x.Month==date.Month)?.Amount ?? 0)).ToArray();
        await tx.CommitAsync(ct);
        return new(orderCount,customers,low,captured,refunded,groups.OrderBy(x=>x.Status).Select(x=>new StatusCountDto(x.Status.ToString(),x.Count)).ToArray(),months,now);
    }
    public async Task<AdminPageDto<AdminOrderDto>> OrdersAsync(int page,CancellationToken ct)
    {
        var skip=Offset(page); await using var db=await factory.CreateDbContextAsync(ct);
        var query=db.Orders.AsNoTracking(); var count=await query.CountAsync(ct);
        var rows=await query.OrderByDescending(x=>x.CreatedAtUtc).ThenBy(x=>x.Id).Skip(skip).Take(Size)
            .Select(x=>new AdminOrderDto(x.Id,x.OrderNumber,x.CustomerId,x.Status.ToString(),x.Items.Sum(i=>i.UnitPrice*i.Quantity),x.CreatedAtUtc)).ToListAsync(ct);
        return new(rows,page,Size,count);
    }
    public async Task<AdminPageDto<AdminCustomerDto>> CustomersAsync(int page,CancellationToken ct)
    {
        var skip=Offset(page); await using var db=await factory.CreateDbContextAsync(ct);
        var query=Customers(db); var count=await query.CountAsync(ct);
        return new(await query.OrderBy(x=>x.Email).ThenBy(x=>x.Id).Skip(skip).Take(Size).Select(x=>new AdminCustomerDto(x.Id,x.Email ?? "",x.IsActive)).ToListAsync(ct),page,Size,count);
    }
    public async Task<AdminPageDto<AdminStockDto>> StocksAsync(int page,CancellationToken ct)
    {
        var skip=Offset(page); await using var db=await factory.CreateDbContextAsync(ct);
        var query=from s in db.InventoryItems.AsNoTracking() join v in db.Variants on s.VariantId equals v.Id
            join p in db.Products on v.ProductId equals p.Id
            select new { s.Id,VariantId=v.Id,v.Sku,v.Name,s.Available,s.Reserved,s.Sold,Threshold=s.LowStockThreshold,Retired=v.IsDeleted || p.IsDeleted };
        var count=await query.CountAsync(ct);
        return new(await query.OrderBy(x=>x.Sku).ThenBy(x=>x.Id).Skip(skip).Take(Size).Select(x=>new AdminStockDto(x.Id,x.VariantId,x.Sku,x.Name,x.Available,x.Reserved,x.Sold,x.Threshold,x.Retired)).ToListAsync(ct),page,Size,count);
    }
    public async Task<AdminPageDto<AdminAuditDto>> AuditsAsync(int page,CancellationToken ct)
    {
        var skip=Offset(page); await using var db=await factory.CreateDbContextAsync(ct);
        var count=await db.AuditLogs.CountAsync(ct);
        var rows=await db.AuditLogs.AsNoTracking().OrderByDescending(x=>x.OccurredAtUtc).ThenBy(x=>x.Id).Skip(skip).Take(Size)
            .Select(x=>new AdminAuditDto(x.Id,x.ActorId,x.ResourceId,x.Action,x.CorrelationId,x.OccurredAtUtc)).ToListAsync(ct);
        return new(rows,page,Size,count);
    }
    public async Task<AdminPageDto<AdminMovementDto>> MovementsAsync(Guid stockId,int page,CancellationToken ct)
    {
        var skip=Offset(page); await using var db=await factory.CreateDbContextAsync(ct);
        if(!await db.InventoryItems.AnyAsync(x=>x.Id==stockId,ct)) throw new ResourceNotFoundException();
        var query=db.Movements.AsNoTracking().Where(x=>x.InventoryItemId==stockId);
        var count=await query.CountAsync(ct);
        var rows=await query.OrderByDescending(x=>x.OccurredAtUtc).ThenBy(x=>x.Id).Skip(skip).Take(Size)
            .Select(x=>new AdminMovementDto(x.Id,x.Kind.ToString(),x.AvailableDelta,x.ReservedDelta,x.SoldDelta,x.OrderId,x.Reason,x.OccurredAtUtc)).ToListAsync(ct);
        return new(rows,page,Size,count);
    }

    public async Task<AdminPageDto<AdminProductListDto>> ProductsAsync(int page,CancellationToken ct)
    {
        var skip=Offset(page);await using var db=await factory.CreateDbContextAsync(ct);
        var query=db.Products.AsNoTracking();var count=await query.CountAsync(ct);
        return new(await query.OrderBy(x=>x.Name).ThenBy(x=>x.Id).Skip(skip).Take(Size)
            .Select(x=>new AdminProductListDto(x.Id,x.Name,x.Slug,x.IsDeleted)).ToListAsync(ct),page,Size,count);
    }
    public async Task<AdminPageDto<ManagedCategoryDto>> CategoriesAsync(int page,CancellationToken ct)
    {
        var skip=Offset(page);await using var db=await factory.CreateDbContextAsync(ct);
        var count=await db.Categories.CountAsync(ct);
        var rows=await db.Categories.OrderBy(x=>x.Name).ThenBy(x=>x.Id).Skip(skip).Take(Size).ToListAsync(ct);
        return new(rows.Select(x=>new ManagedCategoryDto(x.Id,x.Name,x.Slug,Convert.ToBase64String(db.Entry(x).Property<byte[]>("RowVersion").CurrentValue!))).ToArray(),page,Size,count);
    }

    public async Task<AdminPageDto<AdminAuditDto>> ActivityAsync(Guid id,int page,CancellationToken ct)
    {
        var skip=Offset(page);await using var db=await factory.CreateDbContextAsync(ct);
        var query=db.AuditLogs.AsNoTracking().Where(x=>x.ResourceId==id);
        var count=await query.CountAsync(ct);
        return new(await query.OrderByDescending(x=>x.OccurredAtUtc).ThenBy(x=>x.Id).Skip(skip).Take(Size)
            .Select(x=>new AdminAuditDto(x.Id,x.ActorId,x.ResourceId,x.Action,x.CorrelationId,x.OccurredAtUtc)).ToListAsync(ct),page,Size,count);
    }
}

