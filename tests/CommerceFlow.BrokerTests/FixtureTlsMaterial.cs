using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net;
namespace CommerceFlow.BrokerTests;

// Generated fixture material only, never an installed/production certificate.
// Retain the original encrypted PFX for the worker instead of re-exporting a
// Windows-imported private key whose export policy can prohibit that operation.
internal sealed class FixtureTlsMaterial:IDisposable
{
    private readonly byte[] _encrypted;
    public string Password {get;}
    private FixtureTlsMaterial(byte[] encrypted,string password){_encrypted=encrypted;Password=password;}
    public static FixtureTlsMaterial Create()
    {
        using var rsa=RSA.Create(2048);var request=new CertificateRequest("CN=localhost",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();san.AddDnsName("localhost");san.AddIpAddress(IPAddress.Loopback);request.CertificateExtensions.Add(san.Build());
        using var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddDays(1));
        var password=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return new(generated.Export(X509ContentType.Pkcs12,password),password);
    }
    public byte[] CopyEncryptedPkcs12()=>_encrypted.ToArray();
    public X509Certificate2 ImportServerCertificate()=>X509CertificateLoader.LoadPkcs12(_encrypted,Password,X509KeyStorageFlags.UserKeySet);
    public void Dispose()=>CryptographicOperations.ZeroMemory(_encrypted);
}
