using System.Net;
using System.Security.Cryptography.X509Certificates;
using CommerceFlow.Deployment;
using CommerceFlow.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace CommerceFlow.IntegrationTests;

public sealed class Phase10DeploymentMaterial : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "CommerceFlowPhase10Tests_" + Guid.NewGuid().ToString("N"));
    public Phase10DeploymentMaterial() => DemoSettings.Initialize(Root);
    public string Read(string name) => File.ReadAllText(Path.Combine(Root, name));
    public void Dispose()
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(Root), "^CommerceFlowPhase10Tests_[a-f0-9]{32}$") || Path.GetDirectoryName(Root) != Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar))
            throw new InvalidOperationException("Unsafe generated material cleanup.");
        Directory.Delete(Root, true);
    }
}

public sealed class Phase10DeploymentTests(Phase10DeploymentMaterial material) : IClassFixture<Phase10DeploymentMaterial>
{
    [Fact] public void Secured_demo_without_mounted_secrets_fails_closed()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration["Deployment:SecuredLocalDemo"] = "true";
        Assert.Throws<InvalidOperationException>(() => builder.AddDeploymentConfiguration());
    }
    [Fact] public async Task Generated_OpenAPI_requires_the_real_delivery_scope_and_contains_request_schemas()
    {
        var key = NotificationTestSupport.Key();
        await using var app = CommerceFlow.Notifications.Worker.NotificationHost.Build([
            "--environment", "Development", "--Notifications:SigningKey", key, "--Notifications:EnableWorker", "false",
            "--ConnectionStrings:Notifications", "Server=localhost;Database=CommerceFlowNotificationsDocumentation;Integrated Security=True;Encrypt=True",
            "--Logging:EventLog:LogLevel:Default", "None"]);
        app.Urls.Add("http://127.0.0.1:0"); await app.StartAsync();
        using var client = new HttpClient { BaseAddress = NotificationTestSupport.Address(app) };
        using (var anonymous = await client.GetAsync("/openapi/v1.json")) Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", NotificationTestSupport.Token(key));
        using (var wrongScope = await client.GetAsync("/openapi/v1.json")) Assert.Equal(HttpStatusCode.Forbidden, wrongScope.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", NotificationTestSupport.Token(key, scope: CommerceFlow.Contracts.Notifications.V1.DeliveryProtocol.ReadScope));
        using var response = await client.GetAsync("/openapi/v1.json"); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.True(root.GetProperty("paths").TryGetProperty("/internal/v1/deliveries", out var delivery));
        Assert.True(delivery.GetProperty("post").TryGetProperty("requestBody", out _));
        Assert.Equal("bearer", root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer").GetProperty("scheme").GetString());
        Assert.True(root.GetProperty("components").GetProperty("schemas").EnumerateObject().Any());
    }
    [Fact] public void Existing_private_material_cannot_be_regenerated()
    {
        var before = material.Read("deployment-id");
        Assert.Throws<InvalidOperationException>(() => DemoSettings.Initialize(material.Root));
        Assert.Equal(before, material.Read("deployment-id"));
    }
    [Fact] public void Profiles_and_machine_credentials_have_independent_signing_keys()
    {
        var keys = new[] { "api-Atomic/Jwt__SigningKey", "api-Distributed/Jwt__SigningKey", "api-Atomic/Services__inventory__SigningKey", "api-Atomic/Services__payments__SigningKey", "api-Atomic/Notifications__SigningKey", "web-Atomic/Notifications__HintSigningKey" }.Select(x => material.Read("secrets/" + x)).ToArray();
        Assert.True(keys.Distinct(StringComparer.Ordinal).Count() == keys.Length);
        Assert.All(keys, x => Assert.True(Convert.FromBase64String(x).Length >= 32));
    }
    [Fact] public void Web_and_gateway_receive_no_SQL_or_setup_credentials()
    {
        foreach (var host in new[] { "web", "gateway" })
        foreach (var profile in new[] { "Atomic", "Distributed" })
        {
            var names = Directory.GetFiles(Path.Combine(material.Root, "secrets", host + "-" + profile)).Select(Path.GetFileName).ToArray();
            Assert.DoesNotContain(names, x => x!.StartsWith("ConnectionStrings", StringComparison.Ordinal) || x.Equals("sa-password", StringComparison.OrdinalIgnoreCase));
        }
    }
    [Fact] public void SQL_transport_requires_encryption_and_certificate_validation()
    {
        foreach (var owner in DemoSettings.Owners)
        {
            var folder = owner switch { "atomic" => "api-Atomic", "ordering" => "api-Distributed", _ => owner };
            var path = Assert.Single(Directory.GetFiles(Path.Combine(material.Root, "secrets", folder), "ConnectionStrings__*").Where(x => !x.EndsWith("Redis", StringComparison.Ordinal)));
            var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(File.ReadAllText(path));
            Assert.True(connection.Encrypt != Microsoft.Data.SqlClient.SqlConnectionEncryptOption.Optional);
            Assert.False(connection.TrustServerCertificate); Assert.Equal("cf_" + owner, connection.UserID);
            Assert.Equal(DemoSettings.Database(owner), connection.InitialCatalog);
        }
    }
    [Fact] public void Service_certificates_chain_to_the_private_CA_and_match_actual_DNS_names()
    {
        using var ca = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(material.Root, "trust/ca.crt"));
        foreach (var host in DemoSettings.Hosts.Concat(["sql", "redis", "rabbitmq"]))
        {
            using var cert = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(material.Root, $"tls/{host}.crt"));
            using var chain = new X509Chain(); chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(ca); chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            Assert.True(chain.Build(cert)); Assert.True(cert.MatchesHostname(host));
            Assert.Contains(cert.Extensions.Cast<X509Extension>(), x => x.Oid?.Value == "2.5.29.35");
            Assert.Contains(cert.Extensions.Cast<X509Extension>(), x => x.Oid?.Value == "2.5.29.14");
            Assert.False(cert.MatchesHostname("unrelated.example"));
        }
    }
    [Fact] public void Retained_certificate_and_key_ring_decrypt_after_provider_restart()
    {
        using var cert = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(material.Root, "tls/notifications.pfx"), material.Read("operator/pfx-password"), X509KeyStorageFlags.EphemeralKeySet);
        var ring = new DirectoryInfo(Path.Combine(material.Root, "test-ring"));
        var first = DataProtectionProvider.Create(ring, b => b.SetApplicationName("phase10-test").ProtectKeysWithCertificate(cert));
        var value = first.CreateProtector("reset-payload").Protect("synthetic-private-payload");
        var second = DataProtectionProvider.Create(ring, b => b.SetApplicationName("phase10-test").ProtectKeysWithCertificate(cert));
        Assert.Equal("synthetic-private-payload", second.CreateProtector("reset-payload").Unprotect(value));
        Assert.DoesNotContain("synthetic-private-payload", string.Join("", ring.GetFiles().Select(x => File.ReadAllText(x.FullName))));
    }
    [Fact] public void Foreign_key_ring_certificate_cannot_decrypt_reset_payload()
    {
        using var cert = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(material.Root, "tls/api.pfx"), material.Read("operator/pfx-password"), X509KeyStorageFlags.EphemeralKeySet);
        using var foreign = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(material.Root, "tls/web.pfx"), material.Read("operator/pfx-password"), X509KeyStorageFlags.EphemeralKeySet);
        var ring = new DirectoryInfo(Path.Combine(material.Root, "foreign-ring"));
        var first = DataProtectionProvider.Create(ring, b => b.SetApplicationName("phase10-isolated").ProtectKeysWithCertificate(cert));
        var value = first.CreateProtector("payload").Protect("synthetic");
        var second = DataProtectionProvider.Create(ring, b => b.SetApplicationName("phase10-isolated").ProtectKeysWithCertificate(foreign));
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => second.CreateProtector("payload").Unprotect(value));
    }
    [Fact] public void SQL_fixture_configuration_cannot_select_an_operator_database()
        => Assert.Throws<InvalidOperationException>(() => TestSqlEndpoint.ForDatabase("CommerceFlowDemoAtomic"));
    [Fact] public void Mounted_secret_profile_requires_explicit_demo_boundary_before_loading_CA()
    {
        var directory = Path.Combine(material.Root, "invalid-secrets"); Directory.CreateDirectory(directory);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration["Deployment:SecretsDirectory"] = directory;
        Assert.Throws<InvalidOperationException>(() => builder.AddDeploymentConfiguration());
    }
}
