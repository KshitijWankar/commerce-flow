using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace CommerceFlow.Deployment;

internal static class DemoSettings
{
    internal static readonly string[] Hosts = ["api", "web", "gateway", "inventory", "payments", "notifications"];
    internal static readonly string[] Owners = ["atomic", "ordering", "inventory", "payments", "notifications"];
    internal static string Database(string owner) => owner switch
    {
        "atomic" => "CommerceFlowDemoAtomic", "ordering" => "CommerceFlowDistributedDemo",
        "inventory" => "CommerceFlowInventoryDemo", "payments" => "CommerceFlowPaymentsDemo",
        "notifications" => "CommerceFlowNotificationsDemo", _ => throw new ArgumentException("Unknown owner.")
    };
    private static string Random() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    internal static void Write(string root, string name, string value)
    {
        var path = Path.Combine(root, name); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(value);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    internal static void FixtureSettings(string directory)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") throw new InvalidOperationException("Fixture trust installation is restricted to an explicit ephemeral CI runner.");
        var root = Path.GetFullPath(directory);
        using var ca = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(root, "trust/ca.crt"));
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser); store.Open(OpenFlags.ReadWrite); store.Add(ca);
        var password = File.ReadAllText(Path.Combine(root, "operator/sa-password"));
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder { DataSource = "localhost,14339", InitialCatalog = "master", UserID = "sa", Password = password, Encrypt = true, TrustServerCertificate = false };
        Write(root, "testing/master-connection", connection.ConnectionString);
    }
    internal static void Initialize(string directory)
    {
        var root = Path.GetFullPath(directory);
        if (Directory.Exists(root)) throw new InvalidOperationException("Never overwrite retained demo credentials. Select a new empty deployment directory.");
        Directory.CreateDirectory(root);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        else
        {
            var security = new System.Security.AccessControl.DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.FullControl,
                System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            System.IO.FileSystemAclExtensions.SetAccessControl(new DirectoryInfo(root), security);
        }
        // This marker binds every lifecycle action to the generated deployment.
        Write(root, "deployment-id", Guid.NewGuid().ToString("N"));
        using var caKey = RSA.Create(3072);
        var caRequest = new CertificateRequest("CN=CommerceFlow Private Demo CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, false));
        using var ca = caRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(2));
        Write(root, "trust/ca.crt", ca.ExportCertificatePem());
        Write(root, "private/ca.key", caKey.ExportPkcs8PrivateKeyPem());
        var pfxPassword = Random();
        foreach (var host in Hosts.Concat(["sql", "redis", "rabbitmq"]))
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder(); names.AddDnsName(host);
            if (host is "gateway" or "sql") { names.AddDnsName("localhost"); names.AddIpAddress(IPAddress.Loopback); }
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, includeKeyIdentifier: true, includeIssuerAndSerial: false));
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new System.Security.Cryptography.OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
            using var publicCert = request.Create(ca, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1), RandomNumberGenerator.GetBytes(16));
            using var cert = publicCert.CopyWithPrivateKey(key);
            Write(root, $"tls/{host}.crt", cert.ExportCertificatePem());
            Write(root, $"tls/{host}.key", key.ExportPkcs8PrivateKeyPem());
            // PFX is binary; Write uses CreateNew for text, so write base64 then decode in place.
            var path = Path.Combine(root, $"tls/{host}.pfx");
            File.WriteAllBytes(path, cert.Export(X509ContentType.Pkcs12, pfxPassword));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        var userKeys = new Dictionary<string, string> { ["Atomic"] = Random(), ["Distributed"] = Random() };
        var deliveryKey = Random(); var hintKey = Random(); var inventoryKey = Random(); var paymentsKey = Random();
        Write(root, "operator/inventory-key", inventoryKey);
        Write(root, "operator/payments-key", paymentsKey);
        Write(root, "operator/notification-key", deliveryKey);
        var sa = "Cf!9" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Write(root, "operator/sa-password", sa);
        Write(root, "operator/profile", "Atomic");
        Write(root, "operator/snapshot-key", Random());
        foreach (var owner in Owners)
        {
            var password = "Cf!9" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            Write(root, $"operator/{owner}-password", password);
            var host = owner is "atomic" or "ordering" ? "api" : owner;
            var profile = owner == "ordering" ? "Distributed" : "Atomic";
            var folder = owner is "atomic" or "ordering" ? $"{host}-{profile}" : host;
            var name = host == "api" ? "CommerceFlow" : char.ToUpperInvariant(owner[0]) + owner[1..];
            Write(root, $"secrets/{folder}/ConnectionStrings__{name}", $"Server=sql;Database={Database(owner)};User ID=cf_{owner};Password={password};Encrypt=True;TrustServerCertificate=False;Connect Timeout=15");
        }
        foreach (var profile in new[] { "Atomic", "Distributed" })
        foreach (var host in Hosts)
        {
            if (profile == "Distributed" && host is "inventory" or "payments" or "notifications") continue;
            var folder = host is "api" or "web" or "gateway" ? $"{host}-{profile}" : host;
            void Secret(string name, string value) => Write(root, $"secrets/{folder}/{name}", value);
            Secret("Kestrel__Certificates__Default__Password", pfxPassword);
            if (host is "api" or "gateway") Secret("Jwt__SigningKey", userKeys[profile]);
            if (host is "api" or "notifications") Secret("Notifications__SigningKey", deliveryKey);
            if (host is "web" or "notifications") Secret("Notifications__HintSigningKey", hintKey);
            if (host is "api" or "inventory") Secret("Services__inventory__SigningKey", inventoryKey);
            if (host is "api" or "payments") Secret("Services__payments__SigningKey", paymentsKey);
        }
        var cachePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Write(root, "redis/users.acl", $"user default off\nuser cf_cache on #{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cachePassword))).ToLowerInvariant()} ~cf:* +@connection +info +ping +get +set +del +unlink +hget +hmget +hgetall +hset +hmset +expire +pexpire +ttl +pttl +eval +evalsha +script|load\n");
        foreach (var profile in new[] { "Atomic", "Distributed" })
            Write(root, $"secrets/api-{profile}/ConnectionStrings__Redis", $"redis:6380,user=cf_cache,password={cachePassword},ssl=true,sslHost=redis,abortConnect=false");
        var brokerUsers = new List<object>(); var permissions = new List<object>();
        foreach (var owner in new[] { "setup", "ordering", "inventory", "payments" })
        {
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var salt = RandomNumberGenerator.GetBytes(4);
            var digest = SHA256.HashData(salt.Concat(Encoding.UTF8.GetBytes(password)).ToArray());
            brokerUsers.Add(new { name = "cf_" + owner, password_hash = Convert.ToBase64String(salt.Concat(digest).ToArray()), hashing_algorithm = "rabbit_password_hashing_sha256", tags = "" });
            permissions.Add(new { user = "cf_" + owner, vhost = "cf_demo", configure = owner == "setup" ? ".*" : "^$", write = owner == "setup" ? ".*" : $"^cf\\.{owner}\\.v1$", read = owner == "setup" ? ".*" : $"^cf\\.(ordering|inventory|payments)\\.v1$|^cf\\.{owner}(\\.error)?$" });
            var uri = $"amqps://cf_{owner}:{password}@rabbitmq:5671/cf_demo";
            Write(root, owner == "setup" ? "operator/broker-uri" : $"secrets/{(owner == "ordering" ? "api-Distributed" : owner)}/RabbitMQ__ConnectionUri", uri);
        }
        Write(root, "rabbitmq/definitions.json", JsonSerializer.Serialize(new { users = brokerUsers, vhosts = new[] { new { name = "cf_demo" } }, permissions }));
        Write(root, "operator/pfx-password", pfxPassword);
    }
}
