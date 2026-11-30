using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CommerceFlow.ServiceDefaults;

public static class DeploymentConfiguration
{
    // Opt-in: existing Windows/user-secrets configuration keeps its precedence.
    public static void AddDeploymentConfiguration(this WebApplicationBuilder builder)
    {
        if (builder.Configuration["Deployment:SecretsDirectory"] is not { Length: > 0 } directory)
        {
            if (builder.Configuration.GetValue<bool>("Deployment:SecuredLocalDemo"))
                throw new InvalidOperationException("The secured demo requires its mounted secret directory.");
            return;
        }
        builder.Configuration.AddKeyPerFile(directory, optional: false, reloadOnChange: false);
        if (!builder.Configuration.GetValue<bool>("Deployment:SecuredLocalDemo"))
            throw new InvalidOperationException("Mounted deployment configuration requires the explicit secured local demo profile.");
        if (!builder.Environment.IsDevelopment())
            throw new InvalidOperationException("The packaged simulators support only the secured local Development demonstration.");
        // Import only this deployment's public CA into the normal current-user trust store.
        // TLS name, chain and expiry validation remain enabled in every client.
        var caPath = builder.Configuration["Deployment:CertificateAuthority"]
            ?? throw new InvalidOperationException("Configure the deployment public CA.");
        using var ca = X509CertificateLoader.LoadCertificateFromFile(caPath);
        using var roots = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        roots.Open(OpenFlags.ReadWrite);
        roots.Add(ca);
        var keyPath = builder.Configuration["Deployment:KeyRingDirectory"]
            ?? throw new InvalidOperationException("Configure an owner-specific persistent key ring.");
        var certificate = X509CertificateLoader.LoadPkcs12FromFile(
            builder.Configuration["Kestrel:Certificates:Default:Path"]!,
            builder.Configuration["Kestrel:Certificates:Default:Password"], X509KeyStorageFlags.EphemeralKeySet);
        // Use the retained service certificate to encrypt persisted key-ring XML.
        builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keyPath))
            .ProtectKeysWithCertificate(certificate);
        builder.Configuration["Observability:Enabled"] = "true";
        builder.Services.AddAntiforgery(o => o.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.Always);
    }
}
