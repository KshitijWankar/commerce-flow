using System.Text;
using System.Text.Json;
using CommerceFlow.Contracts.Distributed.V1;
using CommerceFlow.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
namespace CommerceFlow.Transport.RabbitMQ;

public sealed record RabbitSettings(string Owner,string ConnectionUri)
{
    public Uri Validate()
    {
        if(Owner is not ("ordering" or "inventory" or "payments"))throw new ArgumentException("Unknown broker owner.");
        var uri=new Uri(ConnectionUri,UriKind.Absolute);
        if(uri.Scheme is not ("amqp" or "amqps")||string.IsNullOrEmpty(uri.UserInfo)||uri.UserInfo.Split(':')[0]=="guest"||string.IsNullOrWhiteSpace(uri.AbsolutePath.Trim('/')))
            throw new InvalidOperationException("Configure explicit non-guest credentials and an isolated RabbitMQ vhost.");
        if(uri.Scheme=="amqp"&&!uri.IsLoopback)throw new InvalidOperationException("Non-loopback broker traffic requires TLS.");
        return uri;
    }
}
// One serialized publisher channel; consumption/acks use a different channel.
// The SQL outbox, not client automatic recovery, owns uncertain publications.
public sealed class RabbitTransport(RabbitSettings settings):IMessageTransport,IMessageTransportHealth,IAsyncDisposable
{
    private readonly SemaphoreSlim _publisher=new(1,1);
    private int _consumerConnected;
    public bool IsConnected=>Volatile.Read(ref _consumerConnected)==1;
    internal void ConsumerConnected(bool connected)=>Volatile.Write(ref _consumerConnected,connected?1:0);
    private int _disposed;
    private IConnection? _connection;
    private IChannel? _publish;
    public static string Exchange(string producer)=>"cf."+producer+".v1";
    public static string Queue(string owner)=>"cf."+owner;
    private async Task Connect(CancellationToken ct)
    {
        if(_connection?.IsOpen==true&&_publish?.IsOpen==true)return;
        if(_publish is not null)await _publish.DisposeAsync();
        if(_connection is not null)await _connection.DisposeAsync();
        var factory=new ConnectionFactory{Uri=settings.Validate(),AutomaticRecoveryEnabled=true,NetworkRecoveryInterval=TimeSpan.FromSeconds(5),ConsumerDispatchConcurrency=1};
        _connection=await factory.CreateConnectionAsync(ct);
        _publish=await _connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled:true,publisherConfirmationTrackingEnabled:true),ct);
    }
    public Task PublishAsync(CommerceMessage message,int attemptToken,CancellationToken ct)=>Send(message,attemptToken,false,ct);
    public Task PublishDeadAsync(CommerceMessage message,int attemptToken,CancellationToken ct)=>Send(message,attemptToken,true,ct);
    private async Task Send(CommerceMessage message,int token,bool dead,CancellationToken ct)
    {
        using var activity=MessageTracing.Publish(message.TraceParent);
        activity?.SetTag("messaging.message_id",message.MessageId.ToString("D"));
        var bytes=Encoding.UTF8.GetBytes(MessageSchema.Serialize(message));
        if(token<0)throw new ArgumentException("Invalid attempt generation.");
        if(!dead&&token==0&&message.Producer!=settings.Owner)throw new ArgumentException("A service cannot publish another producer's initial message.");
        if((dead||token>0)&&message.Destination!=settings.Owner)throw new ArgumentException("Retries/quarantine stay with the original consumer.");
        await _publisher.WaitAsync(ct);
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await Connect(timeout.Token);
            var route=dead?"error."+settings.Owner:token>0?"retry."+settings.Owner:message.Destination;
            var properties=new BasicProperties{ContentType="application/json",DeliveryMode=DeliveryModes.Persistent,MessageId=message.MessageId.ToString("N"),
                CorrelationId=message.OrderId.ToString("N"),Type="commerce.v1",Headers=new Dictionary<string,object?>{{"attempt",token}}};
            // With confirmation tracking enabled, a nack or mandatory return
            // faults this await. Never mark an unconfirmed row as published.
            await _publish!.BasicPublishAsync(Exchange(settings.Owner),route,true,properties,bytes,timeout.Token);
        }
        finally{_publisher.Release();}
    }
    public async Task<(IConnection Connection,IChannel Channel)> ConsumerAsync(CancellationToken ct)
    {
        var factory=new ConnectionFactory{Uri=settings.Validate(),AutomaticRecoveryEnabled=false,ConsumerDispatchConcurrency=1};
        var connection=await factory.CreateConnectionAsync(ct);
        try
        {
            var channel=await connection.CreateChannelAsync(cancellationToken:ct);
            await channel.BasicQosAsync(0,8,false,ct);return(connection,channel);
        }
        catch{await connection.DisposeAsync();throw;}
    }
    // Provision with a setup credential. Runtime users get only their scoped
    // exchange/queue permissions; they do not administer all producer topology.
    public static async Task ProvisionAsync(string uri,CancellationToken ct=default)
    {
        var f=new ConnectionFactory{Uri=new Uri(uri),AutomaticRecoveryEnabled=false};
        await using var connection=await f.CreateConnectionAsync(ct);await using var channel=await connection.CreateChannelAsync(cancellationToken:ct);
        foreach(var owner in new[]{"ordering","inventory","payments"})
        {
            await channel.ExchangeDeclareAsync(Exchange(owner),ExchangeType.Direct,true,false,cancellationToken:ct);
            var options=new Dictionary<string,object?>{{"x-queue-type","quorum"},{"x-max-length",10000},{"x-overflow","reject-publish"}};
            await channel.QueueDeclareAsync(Queue(owner),true,false,false,options,cancellationToken:ct);
            await channel.QueueDeclareAsync(Queue(owner)+".error",true,false,false,new Dictionary<string,object?>{{"x-queue-type","quorum"},{"x-max-length",1000},{"x-overflow","reject-publish"},{"x-message-ttl",86400000}},cancellationToken:ct);
            await channel.QueueBindAsync(Queue(owner),Exchange(owner),"retry."+owner,cancellationToken:ct);
            await channel.QueueBindAsync(Queue(owner)+".error",Exchange(owner),"error."+owner,cancellationToken:ct);
        }
        await channel.QueueBindAsync(Queue("ordering"),Exchange("ordering"),"ordering",cancellationToken:ct);
        await channel.QueueBindAsync(Queue("inventory"),Exchange("ordering"),"inventory",cancellationToken:ct);
        await channel.QueueBindAsync(Queue("payments"),Exchange("ordering"),"payments",cancellationToken:ct);
        await channel.QueueBindAsync(Queue("ordering"),Exchange("inventory"),"ordering",cancellationToken:ct);
        await channel.QueueBindAsync(Queue("ordering"),Exchange("payments"),"ordering",cancellationToken:ct);
    }
    public async ValueTask DisposeAsync()
    {
        if(Interlocked.Exchange(ref _disposed,1)!=0)return;
        if(_publish is not null)await _publish.DisposeAsync();if(_connection is not null)await _connection.DisposeAsync();_publisher.Dispose();
    }
}
