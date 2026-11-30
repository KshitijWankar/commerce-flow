using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CommerceFlow.Contracts.Notifications.V1;
using CommerceFlow.Notifications.Infrastructure;
using CommerceFlow.Notifications.Worker;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
namespace CommerceFlow.IntegrationTests;

internal static class NotificationTestSupport
{
    public static string Key()=>Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public static string Token(string key,string audience=DeliveryProtocol.Audience,string scope=DeliveryProtocol.SubmitScope,
        string subject=DeliveryProtocol.Client,string issuer=DeliveryProtocol.Issuer,bool expired=false)
    {
        var now=DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor {
            Issuer=issuer,Audience=audience,IssuedAt=now.AddMinutes(-2),NotBefore=now.AddMinutes(-2),Expires=expired?now.AddMinutes(-1):now.AddMinutes(1),
            Subject=new ClaimsIdentity([new("sub",subject),new("scope",scope)]),
            SigningCredentials=new(new SymmetricSecurityKey(Convert.FromBase64String(key)),SecurityAlgorithms.HmacSha256)
        });
    }
    public static Uri Address(WebApplication app)=>new(Assert.Single(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses));
    public static X509Certificate2 Certificate()
    {
        using var rsa=RSA.Create(2048);var request=new CertificateRequest("CN=localhost",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();names.AddDnsName("localhost");names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddDays(1));
        // Schannel cannot use the ephemeral CNG key created by CreateSelfSigned
        // as a server credential on Windows. Import the private key into the
        // current-user key set; no root trust or machine certificate install.
        var pfx=generated.Export(X509ContentType.Pkcs12);
        try{return X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.UserKeySet);}
        finally{CryptographicOperations.ZeroMemory(pfx);}
    }
}
internal sealed class NotificationSqlFixture:IAsyncLifetime,IDbContextFactory<NotificationDbContext>
{
    private readonly string _name="CommerceFlowNotificationsTests_"+Guid.NewGuid().ToString("N");
    public string Connection {get;}
    public DbContextOptions<NotificationDbContext> Options {get;}
    public NotificationSqlFixture()
    {
        Connection=TestSqlEndpoint.ForDatabase(_name).ConnectionString;
        Options=new DbContextOptionsBuilder<NotificationDbContext>().UseSqlServer(NotificationDatabase.Validate(Connection)).Options;
    }
    public NotificationDbContext CreateDbContext()=>new(Options);
    public async Task InitializeAsync(){await using var db=CreateDbContext();await db.Database.MigrateAsync();Assert.True(await db.Database.CanConnectAsync());}
    public async Task DisposeAsync()
    {
        if(new SqlConnectionStringBuilder(Connection).InitialCatalog!=_name||!_name.StartsWith("CommerceFlowNotificationsTests_",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe test cleanup.");
        await using var db=CreateDbContext();TestSqlEndpoint.AssertCleanup(Connection);await db.Database.EnsureDeletedAsync();
    }
}

