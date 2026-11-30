using System.Security.Claims;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Notifications.V1;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.API.Security;

// A machine credential with a separate key/audience; never returned to a browser.
public sealed class DeliveryAccessTokens:IDeliveryAccessToken
{
    private readonly SymmetricSecurityKey _key;
    public DeliveryAccessTokens(IConfiguration configuration)
    {
        var bytes=Convert.FromBase64String(configuration["Notifications:SigningKey"]??throw new InvalidOperationException("Configure Notifications:SigningKey for remote delivery."));
        if(bytes.Length<32)throw new InvalidOperationException("Service signing key must contain at least 32 random bytes.");
        var userKey=configuration["Jwt:SigningKey"];
        if(!string.IsNullOrWhiteSpace(userKey)&&System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(bytes,Convert.FromBase64String(userKey)))
            throw new InvalidOperationException("Use distinct user and notification-service signing keys.");
        _key=new(bytes);
    }
    public string Create() => CreateScoped(DeliveryProtocol.SubmitScope);
    public string CreateScoped(string scope)
    {
        if (scope is not (DeliveryProtocol.SubmitScope or DeliveryProtocol.ReadScope or CommerceNoticeProtocol.SubmitScope or CommerceNoticeProtocol.ReadScope or CommerceNoticeProtocol.ManageScope))
            throw new ArgumentException("Unknown notification scope.");
        var now=DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor {
            Issuer=DeliveryProtocol.Issuer,Audience=DeliveryProtocol.Audience,IssuedAt=now,NotBefore=now,Expires=now.AddMinutes(1),
            Subject=new ClaimsIdentity([new("sub",DeliveryProtocol.Client),new("scope",scope),new("jti",Guid.NewGuid().ToString("N"))]),
            SigningCredentials=new(_key,SecurityAlgorithms.HmacSha256)
        });
    }
}

