using Microsoft.Extensions.Logging;
using CommerceFlow.Messaging;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Inventory.Infrastructure;
public sealed class InventoryMaintenance(IDbContextFactory<InventoryDbContext> factory,TimeProvider clock,ILogger<InventoryMaintenance> logger):ICommerceMaintenance
{public async Task RunAsync(CancellationToken ct)=>await InventoryConsumer.ExpireAsync(factory,clock,ct,logger);}
