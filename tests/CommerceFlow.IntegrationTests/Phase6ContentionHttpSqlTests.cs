using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CommerceFlow.Contracts.Commerce;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.IntegrationTests;
public sealed partial class Phase6ReplayHttpSqlTests
{
    [Fact]
    public async Task Held_order_lock_returns_retryable_http_conflict_then_original_payment_succeeds()
    {
        await using var api=await Start();await Seed(api);using var client=Client(api);
        var token=await Register(client);client.DefaultRequestHeaders.Authorization=new("Bearer",token);
        var cart=(await client.GetFromJsonAsync<CartDto>("api/v1/cart"))!;
        using(var set=await client.PutAsJsonAsync("api/v1/cart/items/30000000-0000-0000-0000-000000000001",new CartItemRequest(1,cart.Version)))
        {set.EnsureSuccessStatusCode();cart=(await set.Content.ReadFromJsonAsync<CartDto>())!;}
        using var placed=await client.PostAsJsonAsync("api/v1/cart/checkout",new CheckoutRequest(Guid.NewGuid().ToString("N"),cart.Version,cart.Quote,
            new("Lock buyer","12 Test Road",null,"Pune","MH","411001","IN")));
        placed.EnsureSuccessStatusCode();var order=(await placed.Content.ReadFromJsonAsync<CheckoutDto>())!;
        var command=new PaymentRequest(Guid.NewGuid().ToString("N"),SimulatedPaymentOutcome.Success);
        await using var blocker=fixture.CreateDbContext();
        await using(var transaction=await blocker.Database.BeginTransactionAsync())
        {
            var resource="CommerceFlow:order:"+order.OrderId.ToString("N");
            await blocker.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result=sys.sp_getapplock @Resource={resource},@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=1000;
                IF @result<0 THROW 51000,'Test lock failed',1;
                """);
            using var rejected=await client.PostAsJsonAsync($"api/v1/orders/{order.OrderId}/payment",command);
            Assert.Equal(HttpStatusCode.Conflict,rejected.StatusCode);
            var text=await rejected.Content.ReadAsStringAsync();using var problem=JsonDocument.Parse(text);
            Assert.Equal("transaction_contention",problem.RootElement.GetProperty("code").GetString());
            Assert.True(problem.RootElement.GetProperty("retryable").GetBoolean());
            Assert.DoesNotContain("sp_getapplock",text,StringComparison.OrdinalIgnoreCase);
            await transaction.RollbackAsync();
        }
        await using var db=fixture.CreateDbContext();
        Assert.False(await db.Payments.AnyAsync(x=>x.OrderId==order.OrderId));
        using var recovered=await client.PostAsJsonAsync($"api/v1/orders/{order.OrderId}/payment",command);
        recovered.EnsureSuccessStatusCode();
        Assert.Equal(1,await db.Payments.CountAsync(x=>x.OrderId==order.OrderId));
        Assert.Equal(1,await db.CommerceOperations.CountAsync(x=>x.OrderId==order.OrderId&&x.Operation=="pay"));
    }
}
