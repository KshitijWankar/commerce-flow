using System.Security.Cryptography;
using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using Microsoft.EntityFrameworkCore;
namespace CommerceFlow.Messaging;

public sealed class OutgoingMessage
{
    public Guid Id {get;set;}
    public string Destination {get;set;}="";
    public string Body {get;set;}="";
    public DateTimeOffset CreatedAtUtc {get;set;}
    public DateTimeOffset DueAtUtc {get;set;}
    public DateTimeOffset? PublishedAtUtc {get;set;}
    public Guid? LeaseId {get;set;}
    public DateTimeOffset? LeaseUntilUtc {get;set;}
    public int Attempts {get;set;}
}
public sealed class IncomingMessage
{
    public Guid Id {get;set;}
    public string Consumer {get;set;}="";
    public string Hash {get;set;}="";
    public string Body {get;set;}="";
    public string State {get;set;}="Retry";
    public int Failures {get;set;}
    public int Generation {get;set;}
    public DateTimeOffset CreatedAtUtc {get;set;}
    public DateTimeOffset DueAtUtc {get;set;}
    public string? ErrorCode {get;set;}
    public DateTimeOffset? RetryLeaseUntilUtc {get;set;}
    public DateTimeOffset? QuarantinePublishedAtUtc {get;set;}
    public int AttemptToken=>checked(Generation*10+Failures);
}
public sealed class MessageAudit
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid MessageId {get;set;}
    public Guid OrderId {get;set;}
    public string Action {get;set;}="";
    public string Actor {get;set;}="system";
    public string? Reason {get;set;}
    public DateTimeOffset AtUtc {get;set;}
}
public sealed class BusinessReceipt
{
    public Guid Id {get;set;}
    public Guid OrderId {get;set;}
    public Guid CustomerId {get;set;}
    public string Action {get;set;}="";
    public string Hash {get;set;}="";
    public string Response {get;set;}="";
}
public static class MessageSchema
{
    public static void Configure(ModelBuilder model)
    {
        var outgoing=model.Entity<OutgoingMessage>();
        outgoing.ToTable("Outbox","messaging",t=>t.HasCheckConstraint("CK_Outbox_Attempts","[Attempts]>=0"));
        outgoing.ToTable("Outbox","messaging",t=>t.HasCheckConstraint("CK_Outbox_Utc","DATEPART(TZOFFSET,[CreatedAtUtc])=0 AND DATEPART(TZOFFSET,[DueAtUtc])=0"));
        outgoing.HasKey(x=>x.Id);outgoing.Property(x=>x.Id).ValueGeneratedNever();
        outgoing.Property(x=>x.Destination).HasMaxLength(32);outgoing.Property(x=>x.Body).HasMaxLength(65536);
        outgoing.HasIndex(x=>new{x.PublishedAtUtc,x.DueAtUtc,x.LeaseUntilUtc});outgoing.Property<byte[]>("RowVersion").IsRowVersion();
        var incoming=model.Entity<IncomingMessage>();
        incoming.Ignore(x=>x.AttemptToken);incoming.ToTable("Inbox","messaging",t=>t.HasCheckConstraint("CK_Inbox_Budget","[Failures] BETWEEN 0 AND 6 AND [Generation]>=0 AND [State] IN ('Retry','Completed','Quarantined')"));
        incoming.ToTable("Inbox","messaging",t=>t.HasCheckConstraint("CK_Inbox_Utc","DATEPART(TZOFFSET,[CreatedAtUtc])=0 AND DATEPART(TZOFFSET,[DueAtUtc])=0"));
        incoming.HasKey(x=>new{x.Consumer,x.Id});incoming.Property(x=>x.Consumer).HasMaxLength(32);
        incoming.Property(x=>x.Hash).HasMaxLength(64).IsFixedLength();incoming.Property(x=>x.Body).HasMaxLength(65536);
        incoming.Property(x=>x.State).HasMaxLength(20);incoming.Property(x=>x.ErrorCode).HasMaxLength(64);
        incoming.HasIndex(x=>new{x.State,x.DueAtUtc});incoming.Property<byte[]>("RowVersion").IsRowVersion();
        var audit=model.Entity<MessageAudit>();audit.ToTable("Audit","messaging");audit.HasKey(x=>x.Id);
        audit.Property(x=>x.Reason).HasMaxLength(256);audit.Property(x=>x.Action).HasMaxLength(64);audit.Property(x=>x.Actor).HasMaxLength(128);audit.HasIndex(x=>new{x.OrderId,x.AtUtc});
        var receipt=model.Entity<BusinessReceipt>();receipt.ToTable("BusinessReceipts","messaging");receipt.HasKey(x=>x.Id);
        receipt.Property(x=>x.Action).HasMaxLength(64);receipt.Property(x=>x.Hash).HasMaxLength(64).IsFixedLength();receipt.Property(x=>x.Response).HasMaxLength(65536);
    }
    public static string Serialize(CommerceMessage message)
    {
        message.Validate();var body=JsonSerializer.Serialize(message);
        if(System.Text.Encoding.UTF8.GetByteCount(body)>65536)throw new ArgumentException("Message exceeds the transport bound.");return body;
    }
    public static string Hash(string body)=>Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body)));
    public static void Enqueue(DbContext db,CommerceMessage message,DateTimeOffset now)
    {
        var body=Serialize(message);
        db.Set<OutgoingMessage>().Add(new(){Id=message.MessageId,Destination=message.Destination,Body=body,CreatedAtUtc=now,DueAtUtc=now});
    }
    public static async Task QueueAsync(DbContext db,CommerceMessage message,DateTimeOffset now,CancellationToken ct)
    {
        var body=Serialize(message);
        var existing=db.Set<OutgoingMessage>().Local.SingleOrDefault(x=>x.Id==message.MessageId)
            ??await db.Set<OutgoingMessage>().SingleOrDefaultAsync(x=>x.Id==message.MessageId,ct);
        if(existing is null){Enqueue(db,message,now);return;}
        if(existing.Body!=body)throw new ArgumentException("Outbound identity conflict.");
        if(existing.PublishedAtUtc is not null)
        {existing.PublishedAtUtc=null;existing.DueAtUtc=now;existing.LeaseId=null;existing.LeaseUntilUtc=null;}
    }
    public static Task Lock(DbContext db,string resource,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"""
        DECLARE @r int;
        EXEC @r=sys.sp_getapplock @Resource={resource},@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
        IF @r<0 THROW 51000,'Operation contention',1;
        """,ct);
    public static async Task<CommerceMessage?> Replay(DbContext db,CommerceMessage request,CancellationToken ct)
    {
        var id=CommerceMessage.Identity($"effect:{request.OrderId:N}:{request.Kind}:{request.OperationId:N}");
        var row=await db.Set<BusinessReceipt>().SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(row is null)return null;
        if(row.CustomerId!=request.CustomerId||row.Hash!=request.BusinessHash())throw new ArgumentException("Operation identity/content conflict.");
        return JsonSerializer.Deserialize<CommerceMessage>(row.Response)??throw new InvalidOperationException("Receipt is corrupt.");
    }
    public static void Receipt(DbContext db,CommerceMessage request,CommerceMessage response)
    {
        db.Set<BusinessReceipt>().Add(new(){Id=CommerceMessage.Identity($"effect:{request.OrderId:N}:{request.Kind}:{request.OperationId:N}"),
            OrderId=request.OrderId,CustomerId=request.CustomerId,Action=request.Kind.ToString(),Hash=request.BusinessHash(),Response=Serialize(response)});
    }
}
public interface IMessageTransport
{
    Task PublishAsync(CommerceMessage message,int attemptToken,CancellationToken ct);
    Task PublishDeadAsync(CommerceMessage message,int attemptToken,CancellationToken ct);
}
public interface ICommerceConsumer<T> where T:DbContext
{
    string Name {get;}
    Task ApplyAsync(T db,CommerceMessage message,CancellationToken ct);
}

public interface IMessageTransportHealth { bool IsConnected {get;} }
