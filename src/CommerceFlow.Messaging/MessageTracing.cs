using System.Diagnostics;
namespace CommerceFlow.Messaging;
public static class MessageTracing
{
    public static readonly ActivitySource Source=new("CommerceFlow.Messaging");
    public static Activity? Publish(string? traceParent)
    {
        ActivityContext.TryParse(traceParent,null,out var parent);
        return Source.StartActivity("commerce.publish",ActivityKind.Producer,parent)?.SetTag("messaging.system","rabbitmq");
    }
    public static Activity Consume(string? traceParent)
    {
        ActivityContext.TryParse(traceParent,null,out var parent);
        var exported=Source.StartActivity("commerce.consume",ActivityKind.Consumer,parent);
        if(exported is not null)return exported;
        var activity=new Activity("commerce.consume").SetIdFormat(ActivityIdFormat.W3C);
        if(parent!=default)activity.SetParentId(parent.TraceId,parent.SpanId,parent.TraceFlags);
        return activity.Start();
    }
}
