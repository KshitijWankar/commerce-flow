using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommerceFlow.Application.Administration;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Contracts.Commerce;
using CommerceFlow.Domain.Administration;
using CommerceFlow.Domain.Cart;
using CommerceFlow.Domain.Inventory;
using CommerceFlow.Domain.Ordering;
using CommerceFlow.Domain.Payments;
using CommerceFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CommerceFlow.Infrastructure.Commerce;

public sealed class SqlCommerce(IDbContextFactory<CommerceFlowDbContext> factory, TimeProvider clock, ILogger<SqlCommerce>? logger = null, CommerceFlow.Infrastructure.Caching.CommerceReadCache? cache = null) : ICommerce, IAdminCommerce
{
    private static ResourceConflictException Conflict(string message) => new(message);
    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
    private static async Task Lock(CommerceFlowDbContext db, string resource, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @result < 0 THROW 51000, 'Commerce transaction lock timed out.', 1;
            """, ct);

    private static void RequireVersion(CommerceFlowDbContext db, ShoppingCart cart, string version)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(version); } catch (FormatException) { throw new ArgumentException("Invalid cart version."); }
        if (bytes.Length != 8 || !bytes.SequenceEqual(db.Entry(cart).Property<byte[]>("RowVersion").CurrentValue!))
            throw Conflict("Cart changed. Reload it before retrying.");
    }
    private static void Touch(CommerceFlowDbContext db, ShoppingCart cart) =>
        db.Entry(cart).Property(x => x.UpdatedAtUtc).IsModified = true;

    private async Task<ShoppingCart> LoadCart(CommerceFlowDbContext db, Guid customer, bool checkout, CancellationToken ct)
    {
        if (customer == Guid.Empty) throw new ArgumentException("Customer ID required.");
        await Lock(db, "CommerceFlow:cart:" + customer.ToString("N"), ct);
        var cart = await db.Carts.Include(x => x.Items).SingleOrDefaultAsync(x => x.CustomerId == customer, ct);
        var now = clock.GetUtcNow();
        if (cart is null)
        {
            if (checkout) throw Conflict("Cart is empty.");
            cart = new ShoppingCart(customer, now);
            db.Carts.Add(cart);
            await db.SaveChangesAsync(ct);
        }
        if (cart.IsExpired(now))
        {
            if (checkout) throw Conflict("Cart expired. Reload it.");
            cart.Clear(now); Touch(db, cart); await db.SaveChangesAsync(ct);
        }
        return cart;
    }

    private static async Task<CartDto> ViewCart(CommerceFlowDbContext db, ShoppingCart cart, CancellationToken ct)
    {
        var ids = cart.Items.Select(x => x.VariantId).ToArray();
        var variants = await db.Variants.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var productIds = variants.Values.Select(x => x.ProductId).ToArray();
        var activeProducts = await db.Products.AsNoTracking().Where(x => productIds.Contains(x.Id) && !x.IsDeleted).Select(x => x.Id).ToListAsync(ct);
        var stocks = await db.InventoryItems.AsNoTracking().Where(x => ids.Contains(x.VariantId)).ToDictionaryAsync(x => x.VariantId, ct);
        var lines = cart.Items.OrderBy(x => x.VariantId).Select(item =>
        {
            var variant = variants[item.VariantId];
            return new CartLineDto(variant.Id, variant.Sku, variant.Name, item.Quantity, variant.Price,
                stocks.GetValueOrDefault(variant.Id)?.Available ?? 0, !variant.IsDeleted && activeProducts.Contains(variant.ProductId));
        }).ToArray();
        // Availability is deliberately not part of the price quote; checkout rechecks it under locks.
        var quote = Hash(lines.Select(x => new { x.VariantId, x.Quantity, x.UnitPrice, x.Sku, x.Name, x.AvailableForSale, Currency = "INR" }).ToArray());
        return new(cart.Id, Convert.ToBase64String(db.Entry(cart).Property<byte[]>("RowVersion").CurrentValue!),
            quote, cart.ExpiresAtUtc, lines, lines.Sum(x => x.Quantity * x.UnitPrice));
    }

    public async Task<CartDto> CartAsync(Guid customer, CancellationToken ct = default)
    {
        if (cache?.Enabled == true) return await cache.CartAsync(customer, () => CartUncachedAsync(customer, ct), ct);
        return await CartUncachedAsync(customer, ct);
    }
    private async Task<CartDto> CartUncachedAsync(Guid customer, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var cart = await LoadCart(db, customer, false, ct);
        var view = await ViewCart(db, cart, ct);
        await tx.CommitAsync(ct);
        return view;
    }

    public async Task<CartDto> SetItemAsync(Guid customer, Guid variant, CartItemRequest request, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var cart = await LoadCart(db, customer, false, ct);
        RequireVersion(db, cart, request.Version);
        var offered = await (from v in db.Variants join p in db.Products on v.ProductId equals p.Id
            where v.Id == variant && !v.IsDeleted && !p.IsDeleted select v.Id).AnyAsync(ct);
        if (!offered) throw new ResourceNotFoundException();
        var available = await db.InventoryItems.Where(x => x.VariantId == variant).Select(x => (int?)x.Available).SingleOrDefaultAsync(ct) ?? 0;
        if (request.Quantity > available) throw Conflict("Requested quantity is not currently available.");
        if (cart.Items.Count >= 100 && cart.Items.All(x => x.VariantId != variant))
            throw Conflict("Cart is limited to 100 lines.");
        cart.Set(variant, request.Quantity, clock.GetUtcNow()); Touch(db, cart);
        await db.SaveChangesAsync(ct);
        var view = await ViewCart(db, cart, ct);
        await tx.CommitAsync(ct);
        return view;
    }

    public async Task<CartDto> RemoveItemAsync(Guid customer, Guid? variant, CartVersionRequest request, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var cart = await LoadCart(db, customer, false, ct);
        RequireVersion(db, cart, request.Version);
        if (variant is Guid id) cart.Remove(id, clock.GetUtcNow()); else cart.Clear(clock.GetUtcNow());
        Touch(db, cart); await db.SaveChangesAsync(ct);
        var view = await ViewCart(db, cart, ct);
        await tx.CommitAsync(ct);
        return view;
    }

    private static async Task<T?> Replay<T>(CommerceFlowDbContext db, Guid customer, string operation, string key, object request, CancellationToken ct) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length is < 8 or > 80 || !Regex.IsMatch(key, "^[A-Za-z0-9][A-Za-z0-9_.:-]*$"))
            throw new ArgumentException("Idempotency key must be 8..80 ASCII letters, digits or _.:-.");
        await Lock(db, "CommerceFlow:key:" + customer.ToString("N") + ":" + operation + ":" + key, ct);
        var existing = await db.CommerceOperations.SingleOrDefaultAsync(x => x.CustomerId == customer && x.Operation == operation && x.Key == key, ct);
        if (existing is null) return null;
        if (existing.RequestHash != Hash(request)) throw Conflict("Idempotency key was used with another request.");
        return JsonSerializer.Deserialize<T>(existing.ResponseJson) ?? throw new InvalidOperationException("Invalid persisted operation receipt.");
    }
    private void Receipt(CommerceFlowDbContext db, Guid customer, Guid order, string operation, string key, object request, object response) =>
        db.CommerceOperations.Add(new CommerceOperation { CustomerId = customer, OrderId = order, Operation = operation, Key = key,
            RequestHash = Hash(request), ResponseJson = JsonSerializer.Serialize(response), CreatedAtUtc = clock.GetUtcNow() });
    private void Audit(CommerceFlowDbContext db, Guid actor, Guid order, string action, string correlation) =>
        db.AuditLogs.Add(new AuditLog(actor, order, action, correlation, "{}", clock.GetUtcNow()));

    public async Task<CheckoutDto> CheckoutAsync(Guid customer, CheckoutRequest request, string correlation, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Cart lock also serializes creation/consumption. Check receipts before validating the consumed cart.
        await Lock(db, "CommerceFlow:cart:" + customer.ToString("N"), ct);
        var replay = await Replay<CheckoutDto>(db, customer, "checkout", request.IdempotencyKey, request, ct);
        if (replay is not null) return replay;
        var cart = await LoadCart(db, customer, true, ct);
        RequireVersion(db, cart, request.CartVersion);
        if (cart.Items.Count == 0) throw Conflict("Cart is empty.");
        var ids = cart.Items.Select(x => x.VariantId).Order().ToArray();
        var productIds = await db.Variants.Where(x => ids.Contains(x.Id)).Select(x => x.ProductId).Distinct().ToListAsync(ct);
        foreach (var id in productIds.Order())
        {
            var product = await db.Products.FromSqlInterpolated($"SELECT * FROM [catalog].[Products] WITH (HOLDLOCK) WHERE [Id] = {id}").SingleAsync(ct);
            if (product.IsDeleted) throw Conflict("A product is no longer available.");
        }
        var variants = new Dictionary<Guid, CommerceFlow.Domain.Catalog.ProductVariant>();
        foreach (var id in ids)
        {
            var variant = await db.Variants.FromSqlInterpolated($"SELECT * FROM [catalog].[ProductVariants] WITH (HOLDLOCK) WHERE [Id] = {id}").SingleAsync(ct);
            if (variant.IsDeleted) throw Conflict("A variant is no longer available.");
            variants.Add(id, variant);
        }
        var current = await ViewCart(db, cart, ct);
        if (current.Quote != request.Quote) throw Conflict("Prices or offers changed. Review the cart again.");
        var address = request.Shipping;
        var now = clock.GetUtcNow();
        var order = new Order(Guid.NewGuid(), customer, cart.Items.Select(x => OrderItem.Snapshot(variants[x.VariantId], x.Quantity)),
            now, new ShippingAddress(address.Recipient, address.Line1, address.Line2, address.City, address.Region, address.PostalCode, address.CountryCode));
        db.Orders.Add(order);
        // Stable stock-ID lock order is shared by capture/release/refund paths.
        var stockIds = await db.InventoryItems.Where(x => ids.Contains(x.VariantId)).Select(x => x.Id).ToListAsync(ct);
        var stocks = await Stocks(db, stockIds, ct);
        foreach (var line in cart.Items)
        {
            var stock = stocks.Values.SingleOrDefault(x => x.VariantId == line.VariantId);
            if (stock is null || stock.Available < line.Quantity) throw Conflict("Insufficient stock.");
            db.Reservations.Add(stock.Reserve(Guid.NewGuid(), order.Id, line.Quantity, now, TimeSpan.FromMinutes(10)));
        }
        order.TransitionTo(OrderStatus.InventoryReserved, "All lines reserved", now, $"customer:{customer:N}");
        order.TransitionTo(OrderStatus.PaymentPending, "Awaiting simulated payment", now, $"customer:{customer:N}");
        cart.Clear(now); Touch(db, cart);
        var result = new CheckoutDto(order.Id, order.OrderNumber, order.Status.ToString(), order.Total, now.AddMinutes(10));
        Receipt(db, customer, order.Id, "checkout", request.IdempotencyKey, request, result);
        Audit(db, customer, order.Id, "OrderCreated", correlation);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return result;
    }

    private static async Task<Dictionary<Guid, InventoryItem>> Stocks(CommerceFlowDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var result = new Dictionary<Guid, InventoryItem>();
        foreach (var id in ids.Distinct().Order())
            result.Add(id, await db.InventoryItems.FromSqlInterpolated(
                $"SELECT * FROM [inventory].[InventoryItems] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {id}")
                .Include(x => x.Movements).SingleAsync(ct));
        return result;
    }
    private static IQueryable<Order> OrderQuery(CommerceFlowDbContext db) => db.Orders.Include(x => x.Items).Include(x => x.History.OrderBy(h => h.OccurredAtUtc).ThenBy(h => h.To));
    private static async Task<Order> Owned(CommerceFlowDbContext db, Guid customer, Guid id, CancellationToken ct)
    {
        await Lock(db, "CommerceFlow:order:" + id.ToString("N"), ct);
        return await OrderQuery(db).SingleOrDefaultAsync(x => x.Id == id && x.CustomerId == customer, ct) ?? throw new ResourceNotFoundException();
    }
    private static async Task<Order> AdministrativeOrder(CommerceFlowDbContext db,Guid id,CancellationToken ct)
    {
        await Lock(db,"CommerceFlow:order:"+id.ToString("N"),ct);
        return await OrderQuery(db).SingleOrDefaultAsync(x=>x.Id==id,ct) ?? throw new ResourceNotFoundException();
    }

    private static PaymentDto PaymentView(Payment payment, Order order) =>
        new(payment.Id, order.Id, payment.Amount, payment.State.ToString(), order.Status.ToString(), payment.Reason);
    private static async Task<List<InventoryReservation>> Reservations(CommerceFlowDbContext db, Order order, CancellationToken ct) =>
        await db.Reservations.Where(x => x.OrderId == order.Id).OrderBy(x => x.InventoryItemId).ToListAsync(ct);
    private static void VerifyReservations(Order order, List<InventoryReservation> reservations, Dictionary<Guid, InventoryItem> stocks)
    {
        if (reservations.Count != order.Items.Count || order.Items.Any(line =>
            !reservations.Any(r => stocks[r.InventoryItemId].VariantId == line.VariantId && r.Quantity == line.Quantity)))
            throw new InvalidOperationException("Order/reservation integrity mismatch.");
    }
    private static void Release(Order order, List<InventoryReservation> reservations, Dictionary<Guid, InventoryItem> stocks,
        DateTimeOffset now, bool expired, string actor, string reason)
    {
        foreach (var reservation in reservations)
        {
            if (reservation.Status != ReservationStatus.Active) throw new InvalidOperationException("Pending order has a terminal reservation.");
            if (expired && reservation.ExpiresAtUtc <= now) reservation.Expire(stocks[reservation.InventoryItemId], now);
            else reservation.Release(stocks[reservation.InventoryItemId], now);
        }
        order.TransitionTo(expired ? OrderStatus.Failed : OrderStatus.Cancelled, reason, now, actor);
    }

    public async Task<PaymentDto> PayAsync(Guid customer, Guid orderId, PaymentRequest request, bool settle, string correlation, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(request.Outcome) || (settle && request.Outcome == SimulatedPaymentOutcome.Pending))
            throw new ArgumentException("Invalid simulated settlement outcome.");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var order = await Owned(db, customer, orderId, ct);
        var operation = settle ? "settle" : "pay";
        var fingerprint = new { OrderId = orderId, Request = request };
        var replay = await Replay<PaymentDto>(db, customer, operation, request.IdempotencyKey, fingerprint, ct);
        if (replay is not null) return replay;
        if (order.Status != OrderStatus.PaymentPending) throw Conflict("Order is not awaiting payment.");
        var payment = await db.Payments.SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        if (settle)
        {
            if (payment is null || payment.State != PaymentState.Pending) throw Conflict("No pending payment to settle.");
        }
        else
        {
            if (payment is not null) throw Conflict("An order may have only one payment; settle its pending payment instead.");
            payment = new Payment(order.Id, customer, order.Total, clock.GetUtcNow());
            db.Payments.Add(payment);
        }
        var reservations = await Reservations(db, order, ct);
        var stocks = await Stocks(db, reservations.Select(x => x.InventoryItemId), ct);
        VerifyReservations(order, reservations, stocks);
        var now = clock.GetUtcNow();
        if (reservations.Any(x => x.Status != ReservationStatus.Active)) throw new InvalidOperationException("Payment reservations are not active.");
        var expired = reservations.Any(x => x.ExpiresAtUtc <= now);
        if (expired || request.Outcome == SimulatedPaymentOutcome.Failure)
        {
            // Payment failure uses Failed (not Cancelled), with all releases in this transaction.
            foreach (var reservation in reservations)
            {
                if (reservation.Status != ReservationStatus.Active) throw new InvalidOperationException("Reservation is not active.");
                if (expired && reservation.ExpiresAtUtc <= now) reservation.Expire(stocks[reservation.InventoryItemId], now);
                else reservation.Release(stocks[reservation.InventoryItemId], now);
            }
            payment!.Complete(false, expired ? "Reservation expired" : "Simulated decline", now);
            order.TransitionTo(OrderStatus.Failed, payment.Reason!, now, $"customer:{customer:N}");
        }
        else if (request.Outcome == SimulatedPaymentOutcome.Success)
        {
            foreach (var reservation in reservations) reservation.Capture(stocks[reservation.InventoryItemId], now);
            payment!.Complete(true, "Simulated approval (no real funds)", now);
            order.TransitionTo(OrderStatus.Confirmed, payment.Reason!, now, $"customer:{customer:N}");
        }
        var result = PaymentView(payment!, order);
        Receipt(db, customer, order.Id, operation, request.IdempotencyKey, fingerprint, result);
        Audit(db, customer, order.Id, settle ? "PaymentSettled" : "PaymentRequested", correlation);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return result;
    }

    public Task<OrderActionDto> CancelAsync(Guid customer,Guid orderId,OrderActionRequest request,bool refund,string correlation,CancellationToken ct=default) =>
        CancelCoreAsync(customer,orderId,request,refund,correlation,ct,false);
    Task<OrderActionDto> IAdminCommerce.CancelAsync(Guid actor,Guid id,OrderActionRequest request,bool refund,string correlation,CancellationToken ct) =>
        CancelCoreAsync(actor,id,request,refund,correlation,ct,true);
    private async Task<OrderActionDto> CancelCoreAsync(Guid principal,Guid orderId,OrderActionRequest request,bool refund,string correlation,CancellationToken ct,bool administrative)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var order = administrative ? await AdministrativeOrder(db,orderId,ct) : await Owned(db,principal,orderId,ct);
        var customer=order.CustomerId; var actor=administrative ? principal : customer;
        var actorName=(administrative ? "administrator:" : "customer:")+actor.ToString("N");
        var operation = (administrative ? "admin-" : "")+(refund ? "refund" : "cancel");
        var fingerprint = new { OrderId = orderId, Request = request };
        var replay = await Replay<OrderActionDto>(db, actor, operation, request.IdempotencyKey, fingerprint, ct);
        if (replay is not null) return replay;
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 256) throw new ArgumentException("Supply a bounded reason.");
        if (refund && order.Status != OrderStatus.Confirmed) throw Conflict("Only a confirmed pre-fulfillment order can be refunded.");
        if (order.Status is not (OrderStatus.Pending or OrderStatus.InventoryReserved or OrderStatus.PaymentPending or OrderStatus.Confirmed))
            throw Conflict("Order cannot be cancelled/refunded in its current state.");
        var reservations = await Reservations(db, order, ct);
        var stocks = await Stocks(db, reservations.Select(x => x.InventoryItemId), ct);
        if (order.Status != OrderStatus.Pending || reservations.Count > 0) VerifyReservations(order, reservations, stocks);
        var payment = await db.Payments.SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        var now = clock.GetUtcNow();
        Refund? returned = null;
        if (order.Status == OrderStatus.Confirmed)
        {
            if (payment?.State != PaymentState.Succeeded) throw new InvalidOperationException("Confirmed order lacks captured payment.");
            if (reservations.Any(x => x.Status != ReservationStatus.Captured)) throw new InvalidOperationException("Refund reservations are not captured.");
            returned = new Refund(payment, request.Reason, now);
            foreach (var reservation in reservations) reservation.ReturnCaptured(stocks[reservation.InventoryItemId], actor, request.Reason, now);
            db.Refunds.Add(returned);
            order.TransitionTo(OrderStatus.Refunded, request.Reason, now, actorName);
        }
        else
        {
            Release(order, reservations, stocks, now, false, actorName, request.Reason);
            if (payment is not null) payment.Complete(false, "Cancelled before capture", now);
        }
        var result = new OrderActionDto(orderId, order.Status.ToString(), returned?.Id, returned?.Amount ?? 0);
        Receipt(db, actor, order.Id, operation, request.IdempotencyKey, fingerprint, result);
        Audit(db, actor, order.Id, refund ? "OrderRefunded" : "OrderCancelled", correlation);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return result;
    }

    public Task<OrderDto> OrderAsync(Guid customer,Guid orderId,CancellationToken ct=default) => ReadOrderAsync(customer,orderId,ct,false);
    Task<OrderDto> IAdminCommerce.OrderAsync(Guid id,CancellationToken ct) => ReadOrderAsync(Guid.Empty,id,ct,true);
    private async Task<OrderDto> ReadOrderAsync(Guid customer,Guid orderId,CancellationToken ct,bool administrative)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var order = administrative ? await AdministrativeOrder(db,orderId,ct) : await Owned(db,customer,orderId,ct);
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        var refund = await db.Refunds.AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        var a = order.ShippingAddress;
        var result = new OrderDto(order.Id, order.OrderNumber, order.Status.ToString(), order.Total, order.Currency, order.CreatedAtUtc,
            new(a.Recipient, a.Line1, a.Line2, a.City, a.Region, a.PostalCode, a.CountryCode),
            order.Items.Select(x => new OrderLineDto(x.VariantId, x.Sku, x.Name, x.Quantity, x.UnitPrice)).ToArray(),
            order.History.OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.To).Select(x => new StatusChangeDto(x.From?.ToString(), x.To.ToString(), x.OccurredAtUtc, x.Reason)).ToArray(),
            payment is null ? null : PaymentView(payment, order), refund is null ? null : new(refund.Id, refund.Amount, refund.Reason, refund.CreatedAtUtc)) { CustomerId=order.CustomerId };
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<OrderPageDto> OrdersAsync(Guid customer, int page, int pageSize, CancellationToken ct = default)
    {
        if (page is < 1 or > 10000 || pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(page));
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Orders.AsNoTracking().Where(x => x.CustomerId == customer);
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new OrderSummaryDto(x.Id, x.OrderNumber, x.Status.ToString(), x.Items.Sum(i => i.UnitPrice * i.Quantity), x.CreatedAtUtc)).ToListAsync(ct);
        return new(items, page, pageSize, count);
    }

    public async Task FulfillAsync(Guid administrator, Guid orderId, FulfillmentAction action, string correlation, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(db, "CommerceFlow:order:" + orderId.ToString("N"), ct);
        var order = await OrderQuery(db).SingleOrDefaultAsync(x => x.Id == orderId, ct) ?? throw new ResourceNotFoundException();
        var next = action switch { FulfillmentAction.Process => OrderStatus.Processing, FulfillmentAction.Ship => OrderStatus.Shipped,
            FulfillmentAction.Deliver => OrderStatus.Delivered, _ => throw new ArgumentException("Invalid fulfillment action.") };
        if (!Order.CanTransition(order.Status, next)) throw Conflict("Invalid fulfillment transition.");
        order.TransitionTo(next, "Administrator fulfillment", clock.GetUtcNow(), $"administrator:{administrator:N}");
        Audit(db, administrator, orderId, "OrderFulfilled", correlation);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task<int> ExpireAsync(int batchSize, CancellationToken ct = default)
    {
        if (batchSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(batchSize));
        await using var scan = await factory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var ids = await (from r in scan.Reservations join o in scan.Orders on r.OrderId equals o.Id
            where r.Status == ReservationStatus.Active && r.ExpiresAtUtc <= now && o.Status == OrderStatus.PaymentPending
            select o.Id).Distinct().Order().Take(batchSize).ToListAsync(ct);
        var count = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await Lock(db, "CommerceFlow:order:" + id.ToString("N"), ct);
                var order = await OrderQuery(db).SingleAsync(x => x.Id == id, ct);
                if (order.Status != OrderStatus.PaymentPending) continue;
                var reservations = await Reservations(db, order, ct);
                now = clock.GetUtcNow();
                if (!reservations.Any(x => x.Status == ReservationStatus.Active && x.ExpiresAtUtc <= now)) continue;
                var stocks = await Stocks(db, reservations.Select(x => x.InventoryItemId), ct);
                VerifyReservations(order, reservations, stocks);
                Release(order, reservations, stocks, now, true, "system:reservation-expiry", "Reservation expired");
                var payment = await db.Payments.SingleOrDefaultAsync(x => x.OrderId == id, ct);
                if (payment?.State == PaymentState.Pending) payment.Complete(false, "Reservation expired", now);
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); count++;
            }
            catch (Exception error) when (error is DbUpdateException or InvalidOperationException or ArgumentException ||
                error is SqlException { Number: 1205 or 1222 or 51000 })
            {
                // Disposal rolls back this order before continuing the bounded batch.
                // Cancellation and connection failures still fail the batch/stop.
                (logger ?? NullLogger<SqlCommerce>.Instance).LogError(error,
                    "Reservation expiry failed for order {OrderId}; transaction rolled back and will be retried in a later batch.", id);
            }
        }
        return count;
    }
}






