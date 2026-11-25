using System.Text.Json;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Infrastructure.Persistence;

// Explicit Development-only operator workflow. Uses real use cases, never inserts
// invented historical orders or rewrites existing user carts/prices/stock.
public static class DevelopmentOrderDemo
{
    public static async Task<IReadOnlyList<Guid>> SeedAsync(IDbContextFactory<CommerceFlowDbContext> factory,ICommerce commerce,Guid customer,CancellationToken ct=default)
    {
        var result=new List<Guid>();
        foreach(var example in new[]{("approved",SimulatedPaymentOutcome.Success),("declined",SimulatedPaymentOutcome.Failure)})
        {
            var key="demo-checkout-"+example.Item1+"-v1";
            CheckoutDto? order;
            await using(var db=await factory.CreateDbContextAsync(ct))
            {
                var receipt=await db.CommerceOperations.AsNoTracking().SingleOrDefaultAsync(x=>x.CustomerId==customer && x.Operation=="checkout" && x.Key==key,ct);
                order=receipt is null ? null : JsonSerializer.Deserialize<CheckoutDto>(receipt.ResponseJson);
            }
            if(order is null)
            {
                var cart=await commerce.CartAsync(customer,ct);
                if(cart.Items.Count!=0) throw new InvalidOperationException("Demo seeding requires an empty cart; existing items were preserved.");
                cart=await commerce.SetItemAsync(customer,Guid.Parse("30000000-0000-0000-0000-000000000001"),new(1,cart.Version),ct);
                order=await commerce.CheckoutAsync(customer,new(key,cart.Version,cart.Quote,new("Demo operator","12 Demonstration Road",null,"Pune","Maharashtra","411001","IN")),"development-demo",ct);
            }
            await using(var db=await factory.CreateDbContextAsync(ct))
            {
                // A committed terminal operation is already a completed scenario.
                if(!await db.CommerceOperations.AnyAsync(x=>x.CustomerId==customer && x.Operation=="pay" && x.Key=="demo-payment-"+example.Item1+"-v1",ct))
                    await commerce.PayAsync(customer,order.OrderId,new("demo-payment-"+example.Item1+"-v1",example.Item2),false,"development-demo",ct);
            }
            result.Add(order.OrderId);
        }
        return result;
    }
}

