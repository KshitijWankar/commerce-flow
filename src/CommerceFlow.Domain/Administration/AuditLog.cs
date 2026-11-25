using CommerceFlow.Domain.Common;
namespace CommerceFlow.Domain.Administration;

public sealed class AuditLog
{
    public Guid Id { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid ResourceId { get; private set; }
    public string Action { get; private set; } = "";
    public string CorrelationId { get; private set; } = "";
    public string Details { get; private set; } = "";
    public DateTimeOffset OccurredAtUtc { get; private set; }
    private AuditLog() { }
    public AuditLog(Guid actor, Guid resource, string action, string correlation, string details, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        ActorId = Guard.Id(actor, nameof(actor));
        ResourceId = Guard.Id(resource, nameof(resource));
        Action = Guard.Text(action, 64, nameof(action));
        CorrelationId = Guard.Text(correlation, 128, nameof(correlation));
        Details = Guard.Text(details, 1000, nameof(details));
        OccurredAtUtc = Guard.Utc(now, nameof(now));
    }
}

