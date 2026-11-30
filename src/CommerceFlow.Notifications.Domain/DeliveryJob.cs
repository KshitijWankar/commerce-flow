namespace CommerceFlow.Notifications.Domain;

public enum DeliveryState { Pending, Processing, Delivered, Failed, Expired }

public sealed class DeliveryJob
{
    public Guid Id {get;private set;}
    public string ClientId {get;private set;}="";
    public string Fingerprint {get;private set;}="";
    public string? ProtectedPayload {get;private set;}
    public string CorrelationId {get;private set;}="";
    public DeliveryState State {get;private set;}
    public int Attempts {get;private set;}
    public DateTimeOffset CreatedAtUtc {get;private set;}
    public DateTimeOffset ExpiresAtUtc {get;private set;}
    public DateTimeOffset NextAttemptAtUtc {get;private set;}
    public Guid? LeaseId {get;private set;}
    public DateTimeOffset? LeaseUntilUtc {get;private set;}
    public string? ErrorCode {get;private set;}
    private DeliveryJob(){}
    public DeliveryJob(Guid id,string client,string fingerprint,string payload,string correlation,DateTimeOffset expires,DateTimeOffset now)
    {
        Utc(now);Utc(expires);
        if(id==Guid.Empty||string.IsNullOrWhiteSpace(client)||client.Length>80||fingerprint.Length!=64||
            string.IsNullOrWhiteSpace(payload)||payload.Length>20000||string.IsNullOrWhiteSpace(correlation)||correlation.Length>80)
            throw new ArgumentException("Invalid delivery envelope.");
        if(expires<=now||expires>now.AddMinutes(15).AddSeconds(15))throw new ArgumentException("Invalid delivery expiry.");
        Id=id;ClientId=client;Fingerprint=fingerprint;ProtectedPayload=payload;CorrelationId=correlation;
        CreatedAtUtc=now;ExpiresAtUtc=expires;NextAttemptAtUtc=now;
    }
    public bool Claim(DateTimeOffset now)
    {
        Utc(now);
        if(now<CreatedAtUtc)throw new ArgumentException("Time precedes delivery creation.");
        if(State is DeliveryState.Delivered or DeliveryState.Failed or DeliveryState.Expired)return false;
        if(now>=ExpiresAtUtc){Terminal(DeliveryState.Expired,"expired");return false;}
        if(State==DeliveryState.Processing && LeaseUntilUtc>now || State==DeliveryState.Pending && NextAttemptAtUtc>now)return false;
        if(Attempts>=3){Terminal(DeliveryState.Failed,"attempts_exhausted");return false;}
        Attempts++;State=DeliveryState.Processing;LeaseId=Guid.NewGuid();LeaseUntilUtc=now.AddSeconds(30);ErrorCode=null;
        return true;
    }
    public bool Complete(Guid lease,bool success,string? error,DateTimeOffset now)
    {
        Utc(now);
        if(now<CreatedAtUtc)throw new ArgumentException("Time precedes delivery creation.");
        if(State!=DeliveryState.Processing||LeaseId!=lease)return false;
        if(now>=ExpiresAtUtc){Terminal(DeliveryState.Expired,"expired");return true;}
        if(success){Terminal(DeliveryState.Delivered,null);return true;}
        if(Attempts>=3){Terminal(DeliveryState.Failed,error??"delivery_failed");return true;}
        State=DeliveryState.Pending;ErrorCode=error??"delivery_failed";
        NextAttemptAtUtc=now.AddSeconds(5*Attempts);LeaseId=null;LeaseUntilUtc=null;return true;
    }
    private void Terminal(DeliveryState state,string? error)
    {State=state;ErrorCode=error;ProtectedPayload=null;LeaseId=null;LeaseUntilUtc=null;}
    private static void Utc(DateTimeOffset value)
    {if(value.Offset!=TimeSpan.Zero)throw new ArgumentException("UTC timestamp required.");}
}
public sealed class DeliveryAudit
{
    public Guid Id {get;private set;}=Guid.NewGuid();
    public Guid DeliveryId {get;private set;}
    public string Event {get;private set;}="";
    public int Attempt {get;private set;}
    public DateTimeOffset AtUtc {get;private set;}
    private DeliveryAudit(){}
    public DeliveryAudit(DeliveryJob job,string action,DateTimeOffset now)
    {DeliveryId=job.Id;Event=action;Attempt=job.Attempts;AtUtc=now;}
}
