using OpenTelemetry.Exporter;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Core;
using Serilog.Events;
namespace CommerceFlow.ServiceDefaults;

public static class HostingDefaults
{
    public static void AddCommerceDefaults(this WebApplicationBuilder builder,string service)
    {
        builder.AddDeploymentConfiguration();
        if(builder.Configuration.GetValue<bool>("Observability:Enabled"))
        {
            builder.Logging.ClearProviders();
            builder.Services.AddSerilog(new LoggerConfiguration().MinimumLevel.Information().MinimumLevel.Override("CommerceFlow.Infrastructure.Caching",LogEventLevel.Debug)
                .Enrich.FromLogContext().WriteTo.Sink(new RestrictedJsonSink(service)).CreateLogger(),dispose:true);
            var telemetry=builder.Services.AddOpenTelemetry().ConfigureResource(r=>r.AddService(service));
            telemetry.WithTracing(t=>{
                t.SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(builder.Configuration.GetValue<double?>("Observability:TraceRatio")??1)))
                    .AddSource("CommerceFlow.Messaging","CommerceFlow.Commerce","CommerceFlow.Notifications")
                    .AddAspNetCoreInstrumentation(o=>o.RecordException=false)
                    .AddHttpClientInstrumentation(o=>o.RecordException=false)
                    .AddProcessor(new SafeActivityProcessor());
                if(builder.Configuration["Observability:OtlpEndpoint"] is {} endpoint)
                    t.AddOtlpExporter(o=>{o.Endpoint=new Uri(Otlp(endpoint),"v1/traces");o.Protocol=OtlpExportProtocol.HttpProtobuf;o.Headers=builder.Configuration["Observability:OtlpHeaders"];o.TimeoutMilliseconds=1000;});
            });
            telemetry.WithMetrics(m=>{
                m.AddView("http.server.request.duration",new ExplicitBucketHistogramConfiguration { TagKeys=["http.request.method","http.route","http.response.status_code"] });
                m.AddView("http.client.request.duration",new ExplicitBucketHistogramConfiguration { TagKeys=["http.request.method","http.response.status_code","error.type"] });
                m.AddMeter("Microsoft.AspNetCore.Hosting","System.Net.Http","CommerceFlow.Cache","CommerceFlow.Operations");
                if(builder.Configuration["Observability:OtlpEndpoint"] is {} endpoint)
                    m.AddOtlpExporter(o=>{o.Endpoint=new Uri(Otlp(endpoint),"v1/metrics");o.Protocol=OtlpExportProtocol.HttpProtobuf;o.Headers=builder.Configuration["Observability:OtlpHeaders"];o.TimeoutMilliseconds=1000;});
            });
        }
        if(builder.Configuration.GetValue<bool>("GatewayForwarding:Enabled"))
        {
            var proxies=(builder.Configuration["GatewayForwarding:KnownProxy"]??throw new InvalidOperationException("Configure the known proxy address.")).Split(';').Select(IPAddress.Parse).ToArray();
            builder.Services.Configure<ForwardedHeadersOptions>(o=>{
                o.ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedHost|ForwardedHeaders.XForwardedProto;
                o.ForwardLimit=1;o.KnownProxies.Clear();o.KnownIPNetworks.Clear();foreach(var proxy in proxies)o.KnownProxies.Add(proxy);
                foreach(var host in (builder.Configuration["GatewayForwarding:AllowedHosts"]??throw new InvalidOperationException("Configure forwarded host allowlist.")).Split(';'))
                {if(host.Contains('*')||Uri.CheckHostName(host)==UriHostNameType.Unknown)throw new InvalidOperationException("Invalid forwarded host.");o.AllowedHosts.Add(host);}
            });
        }
    }
    public static void UseCommercePrivacy(this WebApplication app)
    {
        if(!app.Configuration.GetValue<bool>("Observability:Enabled"))return;
        app.Use(async(context,next)=>{
            context.Request.Headers.Remove("baggage");
            if(Activity.Current is {} activity)
                foreach(var baggage in activity.Baggage.ToArray())activity.SetBaggage(baggage.Key,null);
            await next();
        });
    }
    private static Uri Otlp(string endpoint)
    {
        var uri=new Uri(endpoint);
        if(!uri.IsAbsoluteUri||!string.IsNullOrEmpty(uri.UserInfo)||!(uri.Scheme=="https"||uri.Scheme=="http"&&uri.IsLoopback))
            throw new InvalidOperationException("OTLP requires HTTPS or isolated loopback HTTP.");
        return uri;
    }
}

public sealed class SafeActivityProcessor:BaseProcessor<Activity>
{
    public override void OnEnd(Activity activity)
    {
        activity.SetStatus(activity.Status);
        foreach(var tag in activity.TagObjects.ToArray())
        {
            var key=tag.Key;
            if(key.Contains("exception",StringComparison.OrdinalIgnoreCase)||key.Contains("statement",StringComparison.OrdinalIgnoreCase)||
                key.Contains("query",StringComparison.OrdinalIgnoreCase)||key.Contains("header",StringComparison.OrdinalIgnoreCase)||
                key.StartsWith("user.",StringComparison.OrdinalIgnoreCase)||key.Contains("email",StringComparison.OrdinalIgnoreCase)||key.Contains("token",StringComparison.OrdinalIgnoreCase))
                activity.SetTag(key,(object?)null);
            else if(key is "url.full" or "http.url" or "http.target")
            {
                var value=tag.Value?.ToString()??"";
                activity.SetTag(key,Uri.TryCreate(value,UriKind.Absolute,out var uri)?new UriBuilder(uri){UserName="",Password="",Query="",Fragment=""}.Uri.GetLeftPart(UriPartial.Path):value.Split('?','#')[0]);
            }
        }
    }
}

// All framework/application logs pass this allowlist. Never render exception
// text or message properties that could contain user input or credentials.
public sealed class RestrictedJsonSink(string service,TextWriter? output=null):ILogEventSink
{
    private static readonly HashSet<string> Identifiers=["OrderId","MessageId","OperationId","TraceId","SpanId"];
    private static readonly HashSet<string> Templates=["Read cache {CacheKind} {CacheOutcome}","Consumed {MessageId} for {OrderId} by {Consumer}",
        "Commerce notification dispatch is unavailable; durable intents retained.","Commerce notice worker unavailable; durable records retained.",
        "Private commerce email simulation unavailable.","Commerce metric snapshot unavailable.","Notification refresh hint unavailable; inbox retained."];
    private static readonly HashSet<string> Categories=["Consumer","CacheKind","CacheOutcome"];
    public void Emit(LogEvent e)
    {
        var safe=new Dictionary<string,object?> {
            ["Timestamp"]=e.Timestamp.ToUniversalTime(),["Level"]=e.Level.ToString(),["Service"]=service,
            ["TraceId"]=Activity.Current?.TraceId.ToHexString(),["SpanId"]=Activity.Current?.SpanId.ToHexString()
        };
        foreach(var pair in e.Properties)
        {
            if(pair.Value is not ScalarValue value)continue;
            var text=value.Value?.ToString()??"";
            if(Identifiers.Contains(pair.Key)&&(Guid.TryParse(text,out _)||System.Text.RegularExpressions.Regex.IsMatch(text,"^[a-fA-F0-9]{16,32}$")))safe[pair.Key]=text;
            if(Categories.Contains(pair.Key)&&System.Text.RegularExpressions.Regex.IsMatch(text,"^[a-zA-Z_-]{1,40}$"))safe[pair.Key]=text;
        }
        var source=e.Properties.GetValueOrDefault("SourceContext")?.ToString().Trim('"')??"unknown";
        safe["Category"]=System.Text.RegularExpressions.Regex.IsMatch(source,"^[a-zA-Z0-9_.+`]{1,200}$")?source:"redacted";
        if(source.StartsWith("CommerceFlow.",StringComparison.Ordinal)&&Templates.Contains(e.MessageTemplate.Text))
            safe["EventTemplate"]=e.MessageTemplate.Text;
        if(e.Exception is not null)safe["ExceptionType"]=e.Exception.GetType().Name;
        (output??Console.Out).WriteLine(JsonSerializer.Serialize(safe));
    }
}
