namespace CommerceFlow.Messaging;
public interface ICommerceMaintenance
{
    Task RunAsync(CancellationToken ct);
}
