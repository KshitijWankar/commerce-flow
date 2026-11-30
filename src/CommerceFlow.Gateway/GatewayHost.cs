using CommerceFlow.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;
namespace CommerceFlow.Gateway;

public static class GatewayHost
{
    public static WebApplication Build(string[] args,Action<IServiceCollection>? configure=null)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {Args=args,ApplicationName=typeof(GatewayHost).Assembly.GetName().Name});
        builder.AddCommerceDefaults("CommerceFlow.gateway");
        builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=65536);
        var web=Destination(builder.Configuration["Gateway:WebBaseUrl"]);
        var api=Destination(builder.Configuration["Gateway:ApiBaseUrl"]);
        if(web==api)throw new InvalidOperationException("Configure distinct Web and API destinations.");
        var publicHosts=(builder.Configuration["Gateway:PublicHosts"]??(builder.Environment.IsDevelopment()?"localhost;127.0.0.1":throw new InvalidOperationException("Configure gateway public hosts."))).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(publicHosts.Length==0||publicHosts.Any(h=>h.Contains('*')||Uri.CheckHostName(h)==UriHostNameType.Unknown))throw new InvalidOperationException("Configure explicit public hosts.");
        var signingKey=Convert.FromBase64String(builder.Configuration["Jwt:SigningKey"]??throw new InvalidOperationException("Configure gateway JWT validation key."));
        if(signingKey.Length<32)throw new InvalidOperationException("JWT key must contain 32 random bytes.");
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o=>{
            o.MapInboundClaims=false;o.IncludeErrorDetails=false;
            o.TokenValidationParameters=new TokenValidationParameters {ValidateIssuer=true,ValidIssuer=builder.Configuration["Jwt:Issuer"]??"CommerceFlow",
                ValidateAudience=true,ValidAudience=builder.Configuration["Jwt:Audience"]??"CommerceFlow.ApiClients",ValidateLifetime=true,RequireExpirationTime=true,
                RequireSignedTokens=true,ValidateIssuerSigningKey=true,IssuerSigningKey=new SymmetricSecurityKey(signingKey),ValidAlgorithms=[SecurityAlgorithms.HmacSha256],ClockSkew=TimeSpan.FromSeconds(5)};
        });
        builder.Services.AddAuthorization(o=>o.AddPolicy("ApiClient",p=>p.RequireAuthenticatedUser()));
        builder.Services.AddRateLimiter(o=>{
            o.RejectionStatusCode=429;
            o.AddPolicy("ingress",ctx=>System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString()??"unknown",
                _=>new System.Threading.RateLimiting.FixedWindowRateLimiterOptions{PermitLimit=600,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
        });
        var routes=new List<RouteConfig> {
            new(){RouteId="catalog",ClusterId="api",Order=0,Match=new(){Path="/api/v1/catalog/{**rest}"},AuthorizationPolicy="anonymous",RateLimiterPolicy="ingress"},
            new(){RouteId="authentication",ClusterId="api",Order=0,Match=new(){Path="/api/v1/auth/{**rest}"},AuthorizationPolicy="anonymous",RateLimiterPolicy="ingress"},
            new(){RouteId="api",ClusterId="api",Order=10,Match=new(){Path="/api/{**rest}"},AuthorizationPolicy="ApiClient",RateLimiterPolicy="ingress"},
            new(){RouteId="web",ClusterId="web",Order=100,Match=new(){Path="/{**rest}"},AuthorizationPolicy="anonymous",RateLimiterPolicy="ingress"}
        };
        builder.Services.AddReverseProxy().LoadFromMemory(routes,[
            new ClusterConfig{ClusterId="web",Destinations=new Dictionary<string,DestinationConfig>{{"web",new(){Address=web.AbsoluteUri}}}},
            new ClusterConfig{ClusterId="api",Destinations=new Dictionary<string,DestinationConfig>{{"api",new(){Address=api.AbsoluteUri}}}}
        ]).AddTransforms(context=>context.AddRequestTransform(t=>{
            if(context.Route.ClusterId=="api")t.ProxyRequest.Headers.Remove("Cookie");
            else t.ProxyRequest.Headers.Remove("Authorization");
            return ValueTask.CompletedTask;
        }));
        configure?.Invoke(builder.Services);
        var app=builder.Build();
        app.UseCommercePrivacy();
        if(builder.Configuration.GetValue<bool>("GatewayForwarding:Enabled"))app.UseForwardedHeaders();
        app.Use(async(ctx,next)=>{
            if(!publicHosts.Contains(ctx.Request.Host.Host,StringComparer.OrdinalIgnoreCase)){ctx.Response.StatusCode=400;return;}
            if(ctx.Request.Headers.Keys.Any(h=>h.Equals("Forwarded",StringComparison.OrdinalIgnoreCase)||h.StartsWith("X-Forwarded-",StringComparison.OrdinalIgnoreCase)||h.StartsWith("X-User",StringComparison.OrdinalIgnoreCase)||h.Equals("X-Roles",StringComparison.OrdinalIgnoreCase)))
            {ctx.Response.StatusCode=400;return;}
            var p=ctx.Request.Path.Value??"";
            if(p.StartsWith("/openapi",StringComparison.OrdinalIgnoreCase)||p.StartsWith("/internal",StringComparison.OrdinalIgnoreCase)||p.StartsWith("/metrics",StringComparison.OrdinalIgnoreCase)||
                p.StartsWith("/api/v1/admin/system",StringComparison.OrdinalIgnoreCase)||p.StartsWith("/health/ready",StringComparison.OrdinalIgnoreCase)||p.StartsWith("/api/v2/commerce/admin/health",StringComparison.OrdinalIgnoreCase))
            {ctx.Response.StatusCode=404;return;}
            await next();
        });
        if(!app.Environment.IsDevelopment())app.UseHsts();
        app.UseHttpsRedirection();app.UseRouting();app.UseRateLimiter();app.UseAuthentication();app.UseAuthorization();
        app.MapGet("/health/live",()=>Results.Ok(new{status="live"})).AllowAnonymous();
        app.MapReverseProxy(); // No retries or mutation hedging; backend authorization remains mandatory.
        return app;
    }
    private static Uri Destination(string? value)
    {
        if(!Uri.TryCreate(value,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!string.IsNullOrEmpty(uri.UserInfo)||uri.AbsolutePath!="/"||!string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Gateway destinations must be fixed HTTPS origins without credentials.");
        return uri;
    }
}
