using Microsoft.AspNetCore.Builder;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.Messaging;
public static class ServiceSecurity
{
    public const string Issuer="CommerceFlow.Internal";
    public static void Add(IServiceCollection services,IConfiguration config,string owner)
    {
        var bytes=Key(config[$"Services:{owner}:SigningKey"]??throw new InvalidOperationException("Configure a separate service signing key."));
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o=>{
            o.MapInboundClaims=false;o.IncludeErrorDetails=false;
            o.TokenValidationParameters=new(){ValidateIssuer=true,ValidIssuer=Issuer,ValidateAudience=true,ValidAudience=$"CommerceFlow.{owner}.Internal",
                ValidateIssuerSigningKey=true,IssuerSigningKey=new SymmetricSecurityKey(bytes),RequireSignedTokens=true,ValidateLifetime=true,
                RequireExpirationTime=true,ClockSkew=TimeSpan.FromSeconds(5),ValidAlgorithms=[SecurityAlgorithms.HmacSha256]};
        });
        services.AddRateLimiter(o=>{
            o.RejectionStatusCode=429;
            o.GlobalLimiter=System.Threading.RateLimiting.PartitionedRateLimiter.Create<Microsoft.AspNetCore.Http.HttpContext,string>(context=>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.User.FindFirst("sub")?.Value??context.Connection.RemoteIpAddress?.ToString()??"unknown",
                    _=>new System.Threading.RateLimiting.FixedWindowRateLimiterOptions{PermitLimit=100,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
        });
        services.AddAuthorization(o=>{
            foreach(var scope in new[]{"read","write","replay"})o.AddPolicy(scope,p=>p.RequireAuthenticatedUser().RequireClaim("sub","commerce-api").RequireClaim("scope",$"{owner}.{scope}"));
        });
    }
    private static byte[] Key(string key)
    {
        var bytes=Convert.FromBase64String(key);
        if(bytes.Length<32)throw new InvalidOperationException("Use a separate random 32-byte service key.");return bytes;
    }
    public static string Token(string key,string owner,string scope)
    {
        if(owner is not ("inventory" or "payments")||scope is not ("read" or "write" or "replay"))throw new ArgumentException("Invalid service credential scope.");
        var now=DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor{
            Issuer=Issuer,Audience=$"CommerceFlow.{owner}.Internal",IssuedAt=now,NotBefore=now,Expires=now.AddMinutes(1),
            Subject=new ClaimsIdentity([new("sub","commerce-api"),new("scope",$"{owner}.{scope}")]),
            SigningCredentials=new(new SymmetricSecurityKey(Key(key)),SecurityAlgorithms.HmacSha256)
        });
    }
}
public sealed record ReplayRequest(Guid ActorId,string Reason);
