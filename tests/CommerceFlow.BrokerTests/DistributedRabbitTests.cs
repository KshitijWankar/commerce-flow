using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Infrastructure.Distributed;
using CommerceFlow.Inventory.Infrastructure;
using CommerceFlow.Messaging;
using CommerceFlow.Payments.Infrastructure;
using CommerceFlow.Transport.RabbitMQ;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
namespace CommerceFlow.BrokerTests;

[Collection("RealRabbitMQ"),Trait("Category","RabbitMQ")]
public sealed class DistributedRabbitTests:IAsyncLifetime
{
    private readonly WorkflowHarness _h=new();
    public Task InitializeAsync()=>_h.InitializeAsync();
    public async Task DisposeAsync()=>await _h.DisposeAsync();
    [Fact]public async Task Durable_broker_checkout_captures_once_and_refund_returns_stock_once()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        var pay=new PaymentRequest("broker-success-payment-key",SimulatedPaymentOutcome.Success);
        var first=await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,pay,false));var replay=await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,pay,false));Assert.Equal(first,replay);
        await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
        var refund=new OrderActionRequest("broker-success-refund-key","Refund before fulfillment");
        var refunded=await _h.Commerce(c=>c.CancelAsync(_h.Customer,order.OrderId,refund,true));Assert.Equal(refunded,await _h.Commerce(c=>c.CancelAsync(_h.Customer,order.OrderId,refund,true)));
        await _h.AwaitPhase(order.OrderId,"Refunded");await _h.AssertBalances(1,0,0,1,1);
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Core.CreateDbContext();return await db.Set<OrderFact>().AnyAsync(x=>x.OrderId==order.OrderId&&x.Kind=="OrderRefunded");});
    }
    [Fact]public async Task Declined_payment_compensates_before_failure_and_restores_available_stock()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("decline-payment-key",SimulatedPaymentOutcome.Failure),false));
        await _h.AwaitPhase(order.OrderId,"Failed");await _h.AssertBalances(1,0,0,0,0);
        await using var db=_h.Sql.Core.CreateDbContext();var saga=await db.Set<CommerceFlow.Domain.Distributed.CheckoutProcess>().SingleAsync(x=>x.Id==order.OrderId);
        Assert.True(saga.InventoryCompensated);Assert.True(saga.PaymentCompensated);
    }
    [Fact]public async Task Two_customers_checking_out_the_last_unit_have_one_reservation_winner()
    {
        var other=Guid.NewGuid();var created=await Task.WhenAll(_h.Checkout(),_h.Checkout(other));
        await WorkflowHarness.Eventually(async()=>{var a=await _h.Order(created[0].OrderId);var b=await _h.Order(created[1].OrderId,other);return new[]{a.Phase,b.Phase}.Count(x=>x=="AwaitingPayment")==1&&new[]{a.Phase,b.Phase}.Count(x=>x=="Failed")==1;});
        await _h.AssertBalances(0,1,0,0,0);
        await Assert.ThrowsAsync<CommerceFlow.Application.Administration.ResourceNotFoundException>(()=>_h.Order(created[0].OrderId,other));
    }
    [Fact]public async Task Consumer_commit_before_ack_is_redelivered_without_duplicate_financial_effects()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");await _h.StopPayments();
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("commit-before-ack-key",SimulatedPaymentOutcome.Success),false));
        await WorkflowHarness.Eventually(async ct=>await _h.Rabbit.ReadyMessages("payments",ct:ct)>0);
        var factory=new ConnectionFactory{Uri=new Uri(_h.Rabbit.UriFor("payments")),AutomaticRecoveryEnabled=false};CommerceMessage message;
        await using(var connection=await factory.CreateConnectionAsync())
        await using(var channel=await connection.CreateChannelAsync())
        {
            var delivery=(await channel.BasicGetAsync(RabbitTransport.Queue("payments"),false))!;Assert.NotNull(delivery);
            message=JsonSerializer.Deserialize<CommerceMessage>(delivery.Body.Span)!;Assert.Equal(WorkKind.AuthorizePayment,message.Kind);
            var consumer=new ReliableConsumer<PaymentsDbContext>(_h.Sql.Payments,new PaymentConsumer(_h.Sql.Clock),_h.Sql.Clock,NullLogger<ReliableConsumer<PaymentsDbContext>>.Instance);
            await consumer.AcceptAsync(message,0);
            // Deliberately dispose the actual channel without acknowledging the
            // already committed business effect; this is real broker redelivery.
        }
        await WorkflowHarness.Eventually(async ct=>await _h.Rabbit.ReadyMessages("payments",ct:ct)>0);
        await using(var connection=await factory.CreateConnectionAsync())
        await using(var channel=await connection.CreateChannelAsync())
        {
            var redelivery=(await channel.BasicGetAsync(RabbitTransport.Queue("payments"),false))!;
            Assert.True(redelivery.Redelivered);Assert.Equal(message.MessageId.ToString("N"),redelivery.BasicProperties.MessageId);
        }
        await _h.StartPayments();await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
        await using var db=_h.Sql.Payments.CreateDbContext();Assert.Equal(1,await db.Set<BusinessReceipt>().CountAsync(x=>x.Action=="AuthorizePayment"));
    }
    [Fact]public async Task Mandatory_unroutable_publish_leaves_the_committed_outbox_pending()
    {
        await _h.Core.StopAsync();await _h.Rabbit.RemoveInventoryRoute();
        var commerce=new DistributedCommerce(_h.Sql.Core,_h.Sql.Clock);var cart=await commerce.CartAsync(_h.Customer);cart=await commerce.SetItemAsync(_h.Customer,_h.Variant,new(1,cart.Version));
        var accepted=await commerce.CheckoutAsync(_h.Customer,new("unroutable-checkout-key",cart.Version,cart.Quote,new("Fixture customer","42 Test Road",null,"Pune","MH","411001","IN")),"unroutable-test");
        await using var transport=new RabbitTransport(new("ordering",_h.Rabbit.UriFor("ordering")));
        var dispatcher=new ReliableDispatcher<CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext>(_h.Sql.Core,transport,_h.Sql.Clock);
        var returned=await Assert.ThrowsAsync<PublishReturnException>(()=>dispatcher.DispatchAsync());
        Assert.Equal((ushort)312,returned.ReplyCode);Assert.Equal("NO_ROUTE",returned.ReplyText);Assert.Equal(RabbitTransport.Exchange("ordering"),returned.Exchange);Assert.Equal("inventory",returned.RoutingKey);
        await using var db=_h.Sql.Core.CreateDbContext();var id=CommerceMessage.Identity($"command:{accepted.OrderId:N}:{accepted.OrderId:N}:{WorkKind.ReserveInventory}");
        Assert.Null((await db.Set<OutgoingMessage>().SingleAsync(x=>x.Id==id)).PublishedAtUtc);Assert.Equal("Reserving",(await commerce.FindAsync(_h.Customer,accepted.OrderId)).Phase);
        await _h.AssertBalances(1,0,0,0,0);
    }
    [Fact]public async Task Retry_budget_survives_service_restart_and_audited_dead_letter_replay_recovers_once()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await using(var db=_h.Sql.Payments.CreateDbContext())await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER [messaging].[FailPaymentReceipt] ON [messaging].[BusinessReceipts] AFTER INSERT AS THROW 51001,'Fixture failure',1;");
        Guid message;
        try
        {
            var accepted=await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("durable-retry-payment",SimulatedPaymentOutcome.Success),false));
            message=CommerceMessage.Identity($"command:{order.OrderId:N}:{accepted.OperationId:N}:{WorkKind.AuthorizePayment}");
            await WaitFailures(message,1);await _h.StopPayments();await _h.StartPayments();
            var delays=new[]{1,1,6,31,121};
            for(var next=2;next<=6;next++){_h.Sql.Clock.Advance(TimeSpan.FromSeconds(delays[next-2]));await WaitFailures(message,next);}
            await WorkflowHarness.Eventually(async ct=>await _h.Rabbit.ReadyMessages("payments",true,ct)>0);
            await using var state=_h.Sql.Payments.CreateDbContext();Assert.Equal("Quarantined",(await state.Set<IncomingMessage>().SingleAsync(x=>x.Id==message)).State);Assert.Empty(await state.Payments.ToListAsync());
        }
        finally{await using var db=_h.Sql.Payments.CreateDbContext();await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [messaging].[FailPaymentReceipt]");}
        using var administrator=await _h.Administrator();
        using var replay=await administrator.PostAsJsonAsync($"api/v2/commerce/admin/messages/payments/{message}/replay",new{Reason="Fixture failure repaired; replay original identity"});Assert.Equal(HttpStatusCode.Accepted,replay.StatusCode);
        await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
        await using var finished=_h.Sql.Payments.CreateDbContext();var receipt=await finished.Set<IncomingMessage>().SingleAsync(x=>x.Id==message);
        Assert.Equal(1,receipt.Generation);Assert.Equal("Completed",receipt.State);Assert.Equal(1,await finished.Set<MessageAudit>().CountAsync(x=>x.MessageId==message&&x.Action=="AdministratorReplay"));
    }
    [Fact]public async Task RabbitMQ_interruption_retains_committed_work_and_resumes_without_overselling()
    {
        await BrokerProcessControl.RunAsync("pause");OperationAcceptedDto order;
        try
        {
            order=await _h.Checkout();Assert.Equal("Reserving",(await _h.Order(order.OrderId)).Phase);
            await using var db=_h.Sql.Core.CreateDbContext();Assert.True(await db.Set<OutgoingMessage>().AnyAsync(x=>x.PublishedAtUtc==null));
        }
        finally{await BrokerProcessControl.RunAsync("unpause");}
        // Move the controlled business clock beyond a possible abandoned publish
        // lease, rather than sleeping and assuming that recovery completed.
        _h.Sql.Clock.Advance(TimeSpan.FromSeconds(31));await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("broker-interruption-pay",SimulatedPaymentOutcome.Success),false));
        await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
    }
    [Fact]public async Task A_real_independent_inventory_process_restart_resumes_queued_work()
    {
        await _h.StopInventory();await using var first=await InventoryProcess.Start(_h);var firstPid=first.Id;await first.KillAsync();
        var order=await _h.Checkout();await WorkflowHarness.Eventually(async ct=>await _h.Rabbit.ReadyMessages("inventory",ct:ct)>0);
        await using var restarted=await InventoryProcess.Start(_h);Assert.NotEqual(firstPid,restarted.Id);
        await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("independent-restart-pay",SimulatedPaymentOutcome.Success),false));
        await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
    }
    [Fact]public async Task Confirmed_queue_publication_survives_a_real_broker_restart_with_its_volume()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");await _h.StopPayments();
        var accepted=await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("broker-volume-restart",SimulatedPaymentOutcome.Success),false));
        var id=CommerceMessage.Identity($"command:{order.OrderId:N}:{accepted.OperationId:N}:{WorkKind.AuthorizePayment}");
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Core.CreateDbContext();return await db.Set<OutgoingMessage>().AnyAsync(x=>x.Id==id&&x.PublishedAtUtc!=null);});
        await BrokerProcessControl.RunAsync("restart");
        await WorkflowHarness.Eventually(async ct=>await _h.Rabbit.ReadyMessages("payments",ct:ct)>0);
        await _h.StartPayments();await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
    }
    [Fact]public async Task Pending_settlement_and_late_reordered_result_cannot_undo_a_confirmed_order()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("pending-authorization",SimulatedPaymentOutcome.Pending),false));await _h.AwaitPhase(order.OrderId,"PaymentPending");
        CommerceMessage late;
        await using(var db=_h.Sql.Payments.CreateDbContext())late=JsonSerializer.Deserialize<CommerceMessage>((await db.Set<BusinessReceipt>().SingleAsync(x=>x.OrderId==order.OrderId&&x.Action=="AuthorizePayment")).Response)!;
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("pending-settlement",SimulatedPaymentOutcome.Success),true));await _h.AwaitPhase(order.OrderId,"Confirmed");
        var reordered=late with{MessageId=Guid.NewGuid()};await using var transport=new RabbitTransport(new("payments",_h.Rabbit.UriFor("payments")));await transport.PublishAsync(reordered,0,default);
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Core.CreateDbContext();return await db.Set<IncomingMessage>().AnyAsync(x=>x.Id==reordered.MessageId&&x.State=="Completed");});
        Assert.Equal("Confirmed",(await _h.Order(order.OrderId)).Phase);await _h.AssertBalances(0,0,1,1,0);
        await using var core=_h.Sql.Core.CreateDbContext();Assert.Equal(5999,(await core.Set<FinancialProjection>().SingleAsync(x=>x.OrderId==order.OrderId)).Captured);
    }
    [Fact]public async Task Persisted_deadline_expires_pending_payment_and_compensates_without_charging()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("pending-expiry-payment",SimulatedPaymentOutcome.Pending),false));await _h.AwaitPhase(order.OrderId,"PaymentPending");
        _h.Sql.Clock.Advance(TimeSpan.FromMinutes(10));await _h.AwaitPhase(order.OrderId,"Failed");await _h.AssertBalances(1,0,0,0,0);
    }
    [Fact]public async Task Reconciliation_finishes_refund_from_owned_HTTP_evidence_when_result_consumption_fails()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,new("reconcile-original-payment",SimulatedPaymentOutcome.Success),false));await _h.AwaitPhase(order.OrderId,"Confirmed");
        const string key="reconcile-refund-operation";
        var operation=CommerceMessage.Identity($"DistributedRefund:{_h.Customer:N}:{order.OrderId:N}:{key}");
        var stockCommand=CommerceMessage.Identity($"command:{order.OrderId:N}:{operation:N}:{WorkKind.CancelInventory}");
        var moneyCommand=CommerceMessage.Identity($"command:{order.OrderId:N}:{operation:N}:{WorkKind.CancelOrRefundPayment}");
        var stockReply=CommerceMessage.Identity($"reply:{stockCommand:N}:{WorkKind.InventoryCancelled}");
        var moneyReply=CommerceMessage.Identity($"reply:{moneyCommand:N}:{WorkKind.PaymentCancelled}");
        await using(var db=_h.Sql.Core.CreateDbContext())
        {
            // Parameters belong to this setup batch, not the persisted trigger.
            // Only canonical uniqueidentifier conversions enter the trigger body.
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @triggerSql nvarchar(max) = N'
                CREATE TRIGGER [messaging].[BlockCompensationAck] ON [messaging].[Audit]
                AFTER INSERT AS BEGIN
                    IF EXISTS(SELECT 1 FROM inserted
                        WHERE [MessageId] IN (''__StockReply__'',''__MoneyReply__'') AND [Action]=''Consumed'')
                        THROW 51001,''Fixture acknowledgement rollback'',1;
                END';
                SET @triggerSql = REPLACE(@triggerSql, N'__StockReply__', CONVERT(nvarchar(36), @stockReply));
                SET @triggerSql = REPLACE(@triggerSql, N'__MoneyReply__', CONVERT(nvarchar(36), @moneyReply));
                EXEC sys.sp_executesql @triggerSql;
                """,
                new Microsoft.Data.SqlClient.SqlParameter("@stockReply", System.Data.SqlDbType.UniqueIdentifier) { Value = stockReply },
                new Microsoft.Data.SqlClient.SqlParameter("@moneyReply", System.Data.SqlDbType.UniqueIdentifier) { Value = moneyReply });
        }
        try
        {
            await _h.Commerce(c=>c.CancelAsync(_h.Customer,order.OrderId,new(key,"Reconcile actual owned results"),true));
            await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Payments.CreateDbContext();await using var inventory=_h.Sql.Inventory.CreateDbContext();return await db.Refunds.AnyAsync(x=>x.OrderId==order.OrderId)&&await inventory.Fences.AnyAsync(x=>x.OrderId==order.OrderId&&x.State=="Cancelled");});
            _h.Sql.Clock.Advance(TimeSpan.FromSeconds(31));
            await _h.Commerce(async c=>{await c.ReconcileAsync();return true;});
            await _h.AwaitPhase(order.OrderId,"Refunded");
            await _h.AssertBalances(1,0,0,1,1);
            await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Core.CreateDbContext();return await db.Set<IncomingMessage>().CountAsync(x=>x.Id==stockReply||x.Id==moneyReply)==2;});
            await using var core=_h.Sql.Core.CreateDbContext();Assert.Equal(0,await core.Set<IncomingMessage>().CountAsync(x=>(x.Id==stockReply||x.Id==moneyReply)&&x.State=="Completed"));
            Assert.True(await core.Set<MessageAudit>().AnyAsync(x=>x.OrderId==order.OrderId&&x.Action=="ReconciledOwnedServiceState"));
        }
        finally{await using var db=_h.Sql.Core.CreateDbContext();await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [messaging].[BlockCompensationAck]");}
        _h.Sql.Clock.Advance(TimeSpan.FromSeconds(1));
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Core.CreateDbContext();return await db.Set<IncomingMessage>().CountAsync(x=>(x.Id==stockReply||x.Id==moneyReply)&&x.State=="Completed")==2;});
        await _h.AssertBalances(1,0,0,1,1);
    }
    [Fact]public async Task Ordering_host_restart_reloads_the_pending_saga_and_exact_command_receipt()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");await _h.StopPayments();
        var request=new PaymentRequest("ordering-restart-durable-pay",SimulatedPaymentOutcome.Success);
        var accepted=await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,request,false));
        await WorkflowHarness.Eventually(async ct=>await _h.Rabbit.ReadyMessages("payments",ct:ct)>0);
        await _h.RestartCore();
        Assert.Equal(accepted,await _h.Commerce(c=>c.PayAsync(_h.Customer,order.OrderId,request,false)));
        await Assert.ThrowsAsync<CommerceFlow.Application.Administration.ResourceNotFoundException>(()=>_h.Order(order.OrderId,Guid.NewGuid()));
        await _h.StartPayments();await _h.AwaitPhase(order.OrderId,"Confirmed");await _h.AssertBalances(0,0,1,1,0);
    }
    [Fact]public async Task Failed_SQL_retry_handoff_keeps_the_broker_delivery_unacknowledged_until_repair()
    {
        await using(var db=_h.Sql.Inventory.CreateDbContext())await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER [messaging].[BlockInboxPersistence] ON [messaging].[Audit] AFTER INSERT AS THROW 51001,'Fixture unavailable durable handoff',1;");
        OperationAcceptedDto order;
        try
        {
            order=await _h.Checkout();
            await WorkflowHarness.Eventually(async()=>await _h.Rabbit.Redeliveries("inventory")>0);
            await _h.AssertBalances(1,0,0,0,0);
            var id=CommerceMessage.Identity($"command:{order.OrderId:N}:{order.OrderId:N}:{WorkKind.ReserveInventory}");await using var db=_h.Sql.Inventory.CreateDbContext();Assert.False(await db.Set<IncomingMessage>().AnyAsync(x=>x.Id==id));
        }
        finally{await using var db=_h.Sql.Inventory.CreateDbContext();await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [messaging].[BlockInboxPersistence]");}
        await _h.AwaitPhase(order.OrderId,"AwaitingPayment");await _h.AssertBalances(0,1,0,0,0);
    }
    [Fact]public async Task Publisher_confirmation_before_local_recording_replays_after_ordering_restart_once()
    {
        await _h.Core.StopAsync();_h.Sql.Clock.Advance(TimeSpan.FromSeconds(31));var order=await _h.Checkout();
        await using var real=new RabbitTransport(new("ordering",_h.Rabbit.UriFor("ordering")));
        var uncertain=new LostPublishRecord(real);var dispatcher=new ReliableDispatcher<CommerceFlow.Infrastructure.Persistence.CommerceFlowDbContext>(_h.Sql.Core,uncertain,_h.Sql.Clock);
        await Assert.ThrowsAsync<IOException>(()=>dispatcher.DispatchAsync());
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Inventory.CreateDbContext();return await db.Reservations.AnyAsync(x=>x.OrderId==order.OrderId);});
        _h.Sql.Clock.Advance(TimeSpan.FromSeconds(31));await _h.RestartCore();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");await _h.AssertBalances(0,1,0,0,0);
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Core.CreateDbContext();return await db.Set<OutgoingMessage>().AnyAsync(x=>x.Id==uncertain.Message&&x.PublishedAtUtc!=null&&x.Attempts>=2);});
        await using var inventory=_h.Sql.Inventory.CreateDbContext();Assert.Single(await inventory.Reservations.Where(x=>x.OrderId==order.OrderId).ToListAsync());
    }
    private sealed class LostPublishRecord(IMessageTransport real):IMessageTransport
    {
        public Guid Message {get;private set;}
        public async Task PublishAsync(CommerceMessage message,int token,CancellationToken ct)
        {
            await real.PublishAsync(message,token,ct);
            if(message.Kind==WorkKind.ReserveInventory&&Message==Guid.Empty){Message=message.MessageId;throw new IOException("Fixture failure after real broker confirmation, before SQL publication recording.");}
        }
        public Task PublishDeadAsync(CommerceMessage message,int token,CancellationToken ct)=>real.PublishDeadAsync(message,token,ct);
    }
    [Fact]public async Task Distributed_HTTP_enforces_customer_ownership_admin_role_and_service_token_separation()
    {
        var order=await _h.Checkout();await _h.AwaitPhase(order.OrderId,"AwaitingPayment");
        using var client=new HttpClient{BaseAddress=WorkflowHarness.Address(_h.Core)};
        using(var anonymous=await client.GetAsync("api/v2/commerce/orders"))Assert.Equal(HttpStatusCode.Unauthorized,anonymous.StatusCode);
        var email="http-customer-"+Guid.NewGuid().ToString("N")+"@example.test";var password="FixtureOnly!"+Guid.NewGuid().ToString("N")+"a9";
        using(var register=await client.PostAsJsonAsync("api/v1/auth/register",new{Email=email,Password=password}))Assert.Equal(HttpStatusCode.Created,register.StatusCode);
        using var login=await client.PostAsJsonAsync("api/v1/auth/login",new{Email=email,Password=password});Assert.Equal(HttpStatusCode.OK,login.StatusCode);
        var token=await login.Content.ReadFromJsonAsync<CommerceFlow.Contracts.Identity.AccessTokenDto>();Assert.NotNull(token);client.DefaultRequestHeaders.Authorization=new("Bearer",token.AccessToken);
        using(var own=await client.GetAsync("api/v2/commerce/orders"))Assert.Equal(HttpStatusCode.OK,own.StatusCode);
        using(var foreign=await client.GetAsync($"api/v2/commerce/orders/{order.OrderId}"))Assert.Equal(HttpStatusCode.NotFound,foreign.StatusCode);
        using(var admin=await client.GetAsync("api/v2/commerce/admin/inventory"))Assert.Equal(HttpStatusCode.Forbidden,admin.StatusCode);
        using(var legacy=await client.GetAsync("api/v1/orders"))Assert.Equal(HttpStatusCode.Conflict,legacy.StatusCode);
        client.DefaultRequestHeaders.Authorization=new("Bearer",ServiceSecurity.Token(_h.InventoryKey,"inventory","read"));
        using var machine=await client.GetAsync("api/v2/commerce/orders");Assert.Equal(HttpStatusCode.Unauthorized,machine.StatusCode);
        await _h.AssertBalances(0,1,0,0,0);
    }
    [Fact]public async Task Missing_or_incompatible_schema_and_malformed_bodies_are_non_replayable_quarantine()
    {
        var factory=new ConnectionFactory{Uri=new Uri(_h.Rabbit.UriFor("ordering")),AutomaticRecoveryEnabled=false};
        await using var connection=await factory.CreateConnectionAsync();await using var channel=await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled:true,publisherConfirmationTrackingEnabled:true));
        foreach(var raw in new[]{"{}","{\"Version\":99}","not-json"})
        {
            await channel.BasicPublishAsync(RabbitTransport.Exchange("ordering"),"inventory",true,new BasicProperties{DeliveryMode=DeliveryModes.Persistent,ContentType="application/json"},System.Text.Encoding.UTF8.GetBytes(raw));
        }
        await WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Inventory.CreateDbContext();return await db.Set<IncomingMessage>().CountAsync(x=>x.State=="Quarantined"&&x.ErrorCode=="invalid_contract_or_source")==3;});
        await using var inventory=_h.Sql.Inventory.CreateDbContext();Assert.All(await inventory.Set<IncomingMessage>().Where(x=>x.State=="Quarantined").ToListAsync(),x=>Assert.Empty(x.Body));
        Assert.Empty(await inventory.Reservations.ToListAsync());await _h.AssertBalances(1,0,0,0,0);
    }
    private Task WaitFailures(Guid id,int count)=>WorkflowHarness.Eventually(async()=>{await using var db=_h.Sql.Payments.CreateDbContext();return await db.Set<IncomingMessage>().AnyAsync(x=>x.Id==id&&x.Failures==count);});
    [Fact]public async Task Producer_credentials_cannot_publish_to_another_services_exchange()
    {
        var f=new ConnectionFactory{Uri=new Uri(_h.Rabbit.UriFor("inventory")),AutomaticRecoveryEnabled=false};
        await using var connection=await f.CreateConnectionAsync();await using var channel=await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled:true,publisherConfirmationTrackingEnabled:true));
        await Assert.ThrowsAnyAsync<OperationInterruptedException>(async()=>await channel.BasicPublishAsync(RabbitTransport.Exchange("ordering"),"payments",true,new BasicProperties{DeliveryMode=DeliveryModes.Persistent},new byte[]{1}));
        var closed=channel.CloseReason;Assert.NotNull(closed);Assert.Equal((ushort)403,closed.ReplyCode);
    }
}
