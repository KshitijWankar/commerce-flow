using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text.Json;
using CommerceFlow.Notifications.Application;
namespace CommerceFlow.Notifications.Infrastructure;

// Local simulator only. Credentials never enter a public web directory or logs.
public sealed class PrivateMailSink(string directory):IDeliverySink
{
    public static string DefaultDirectory=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CommerceFlow","NotificationsOutbox");
    private void EnsureDirectory()
    {
        if(!Path.IsPathFullyQualified(directory)||Path.GetFullPath(directory).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).Any(x=>x.Equals("wwwroot",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Configure a private absolute notifications directory.");
        if(OperatingSystem.IsWindows())
        {
            var info=Directory.CreateDirectory(directory);var rules=new DirectorySecurity();
            rules.SetAccessRuleProtection(true,false);
            rules.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            info.SetAccessControl(rules);
        }
        else Directory.CreateDirectory(directory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
    }
    public async Task WriteAsync(DeliveryMail mail,CancellationToken ct)
    {
        await WriteBytesAsync(mail.DeliveryId,JsonSerializer.SerializeToUtf8Bytes(mail),ct);
    }
    public Task WriteCommerceAsync(CommerceFlow.Contracts.Notifications.V1.CommerceNotice notice,CancellationToken ct)
    {
        notice.Validate();
        return WriteBytesAsync(notice.Id,JsonSerializer.SerializeToUtf8Bytes(notice),ct);
    }
    private async Task WriteBytesAsync(Guid id,byte[] bytes,CancellationToken ct)
    {
        EnsureDirectory();
        var path=Path.Combine(directory,id.ToString("N")+".json");
        var temporary=Path.Combine(directory,id.ToString("N")+"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            var options=new FileStreamOptions {Access=FileAccess.Write,Mode=FileMode.CreateNew,Share=FileShare.None,Options=FileOptions.Asynchronous};
            if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            await using(var file=new FileStream(temporary,options))
            {await file.WriteAsync(bytes,ct);await file.FlushAsync(ct);}
            try{File.Move(temporary,path,false);}
            catch(IOException) when(File.Exists(path))
            {
                var existing=await File.ReadAllBytesAsync(path,ct);
                if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(existing),SHA256.HashData(bytes)))
                    throw new IOException("Delivery identity conflicts with an existing local file.");
            }
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public async Task PurgeCommerceAsync(DateTimeOffset now,CancellationToken ct)
    {
        EnsureDirectory();
        foreach(var path in Directory.EnumerateFiles(directory,"*.json").OrderBy(File.GetLastWriteTimeUtc).Take(100))
        {
            ct.ThrowIfCancellationRequested();
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var id))continue;
            try
            {
                var fact=JsonSerializer.Deserialize<CommerceFlow.Contracts.Notifications.V1.CommerceNotice>(await File.ReadAllBytesAsync(path,ct));
                if(fact is null||fact.Id!=id)continue;fact.Validate();
                if(fact.OccurredAtUtc<now.AddDays(-30))File.Delete(path);
            }
            catch(Exception error) when(error is JsonException or ArgumentException or IOException){}
        }
        foreach(var path in Directory.EnumerateFiles(directory,"*.tmp").OrderBy(File.GetLastWriteTimeUtc).Take(100))
        {
            var parts=Path.GetFileName(path).Split('.');
            if(parts.Length==3&&Guid.TryParseExact(parts[0],"N",out _)&&Guid.TryParseExact(parts[1],"N",out _)&&File.GetLastWriteTimeUtc(path)<now.UtcDateTime.AddDays(-1))
                try{File.Delete(path);}catch(IOException){}
        }
    }
    public async Task PurgeExpiredAsync(DateTimeOffset now,CancellationToken ct)
    {
        EnsureDirectory();
        // A process can die before finally/atomic rename, leaving partial private
        // files. Only our exact temp names older than the maximum credential
        // lifetime plus a grace window can be removed; active writes are kept.
        foreach(var path in Directory.EnumerateFiles(directory,"*.tmp").OrderBy(File.GetLastWriteTimeUtc).Take(100))
        {
            ct.ThrowIfCancellationRequested();
            var parts=Path.GetFileName(path).Split('.');
            if(parts.Length!=3||!Guid.TryParseExact(parts[0],"N",out _)||!Guid.TryParseExact(parts[1],"N",out _))continue;
            if(File.GetLastWriteTimeUtc(path)>now.UtcDateTime.AddMinutes(-16))continue;
            try{File.Delete(path);}catch(IOException){/* Still held by a writer: leave it for the next sweep. */}
        }
        foreach(var path in Directory.EnumerateFiles(directory,"*.json").Where(path=>Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out _)).OrderBy(File.GetLastWriteTimeUtc).Take(100))
        {
            ct.ThrowIfCancellationRequested();
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var id)||new FileInfo(path).Length>8192)continue;
            try
            {
                var mail=JsonSerializer.Deserialize<DeliveryMail>(await File.ReadAllTextAsync(path,ct));
                if(mail is not null&&mail.DeliveryId==id&&mail.ExpiresAtUtc<=now)File.Delete(path);
            }
            catch(JsonException){/* Unrecognized files are never deleted. */}
        }
    }
}
