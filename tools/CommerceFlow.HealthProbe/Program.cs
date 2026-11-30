// Liveness is deliberately independent of SQL/broker readiness. A broker outage
// must not remove the durable SQL admission endpoint or cause a restart loop.
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
try
{
    var host = Environment.GetEnvironmentVariable("CF_HEALTH_HOST") ?? throw new InvalidOperationException();
    if (host is not ("api" or "web" or "gateway" or "inventory" or "payments" or "notifications")) throw new InvalidOperationException();
    using var client = new HttpClient();
    using var response = await client.GetAsync($"https://{(host == "gateway" ? "localhost" : host)}:8443/health/live", deadline.Token);
    return response.IsSuccessStatusCode ? 0 : 1;
}
catch { return 1; }
