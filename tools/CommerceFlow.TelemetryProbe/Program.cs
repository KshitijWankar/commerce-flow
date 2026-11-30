using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=1048576);
var key=Environment.GetEnvironmentVariable("CF_OTLP_PROBE_KEY")??throw new InvalidOperationException("An isolated probe key is required.");
var canary=Environment.GetEnvironmentVariable("CF_OTLP_PROBE_CANARY")??throw new InvalidOperationException("A privacy canary is required.");
var app=builder.Build();var batches=new ConcurrentQueue<byte[]>();var metricBatches=0;var metricPayloads=new ConcurrentQueue<byte[]>();
app.Use(async(c,next)=>{
    if(!System.Net.IPAddress.IsLoopback(c.Connection.RemoteIpAddress??System.Net.IPAddress.None)){c.Response.StatusCode=403;return;}
    if(!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(c.Request.Headers["x-cf-probe-key"].ToString()),Encoding.UTF8.GetBytes(key)))
    {c.Response.StatusCode=401;return;}
    await next();
});
app.MapPost("/v1/traces",async(HttpContext c)=>{
    if(c.Request.ContentType?.StartsWith("application/x-protobuf",StringComparison.OrdinalIgnoreCase)!=true)return Results.BadRequest();
    using var data=new MemoryStream();await c.Request.Body.CopyToAsync(data,c.RequestAborted);
    batches.Enqueue(data.ToArray());while(batches.Count>32)batches.TryDequeue(out _);
    return Results.Bytes([],"application/x-protobuf");
});
app.MapPost("/v1/metrics",async(HttpContext c)=>{
    using var data=new MemoryStream();await c.Request.Body.CopyToAsync(data,c.RequestAborted);
    var body=data.ToArray();if(body.Length>0){Interlocked.Increment(ref metricBatches);metricPayloads.Enqueue(body);while(metricPayloads.Count>16)metricPayloads.TryDequeue(out _);}
    return Results.Bytes([],"application/x-protobuf");
});
app.MapGet("/health/live",()=>Results.Ok(new{status="live"}));
app.MapGet("/evidence/{traceId}",(string traceId)=>{
    if(!System.Text.RegularExpressions.Regex.IsMatch(traceId,"^[a-f0-9]{32}$"))return Results.BadRequest();
    var trace=Convert.FromHexString(traceId);var selected=batches.Where(b=>b.AsSpan().IndexOf(trace)>=0).ToArray();
    var services=new[]{"CommerceFlow.ordering","CommerceFlow.inventory","CommerceFlow.payments","CommerceFlow.notifications","CommerceFlow.web","CommerceFlow.gateway"};
    var spans=new[]{"commerce.publish","commerce.consume","notification.dispatch","notification.deliver"};
    bool Contains(byte[] b,string value)=>b.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value))>=0;
    return Results.Ok(new{TraceIdObserved=selected.Length>0,Services=services.Where(s=>selected.Any(b=>Contains(b,s))).ToArray(),
        Spans=spans.Where(s=>selected.Any(b=>Contains(b,s))).ToArray(),MetricsObserved=Volatile.Read(ref metricBatches)>0,
        ForbiddenDataObserved=batches.Concat(metricPayloads).Any(b=>Contains(b,canary)),TraceBatches=selected.Length});
});
await app.RunAsync();
