using Microsoft.IdentityModel.JsonWebTokens;
using System.Security.Claims;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using Microsoft.IdentityModel.Tokens;

namespace CommerceFlow.API.Security;

public sealed class JwtAccessTokens
{
    public string Issuer { get; }
    public string Audience { get; }
    public SymmetricSecurityKey? Key { get; }
    public bool Configured => Key is not null;

    public JwtAccessTokens(IConfiguration configuration)
    {
        Issuer = configuration["Jwt:Issuer"] ?? "CommerceFlow";
        Audience = configuration["Jwt:Audience"] ?? "CommerceFlow.ApiClients";
        if (string.IsNullOrWhiteSpace(Issuer) || string.IsNullOrWhiteSpace(Audience))
            throw new InvalidOperationException("JWT issuer and audience must be configured.");
        var encoded = configuration["Jwt:SigningKey"];
        if (!string.IsNullOrWhiteSpace(encoded))
        {
            var bytes = Convert.FromBase64String(encoded);
            if (bytes.Length < 32) throw new InvalidOperationException("JWT key must contain at least 32 random bytes.");
            Key = new SymmetricSecurityKey(bytes);
        }
    }

    public AccessTokenDto Issue(AuthenticatedAccount account, DateTimeOffset now)
    {
        if (Key is null) throw new InvalidOperationException("JWT signing is not configured.");
        var claims = new List<Claim>
        {
            new("sub", account.Account.Id.ToString()),
            new("jti", Guid.NewGuid().ToString("N")),
            new("stamp", account.SecurityStamp)
        };
        claims.AddRange(account.Account.Roles.Select(role => new Claim("role", role)));
        var expiry = now.AddMinutes(15);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime, NotBefore = now.UtcDateTime, Expires = expiry.UtcDateTime,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)
        });
        return new(token, expiry);
    }

    public TokenValidationParameters ValidationParameters() => new()
    {
        ValidateIssuer = true, ValidIssuer = Issuer,
        ValidateAudience = true, ValidAudience = Audience,
        ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.FromSeconds(15),
        ValidateIssuerSigningKey = true, RequireSignedTokens = true, IssuerSigningKey = Key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        NameClaimType = "sub", RoleClaimType = "role"
    };
}



