using System.Text.Json;
using CommerceFlow.Notifications.Application;
using CommerceFlow.Notifications.Infrastructure;
namespace CommerceFlow.IntegrationTests;
public sealed class PrivateMailSinkTests:IDisposable
{
    private readonly string _path=Path.Combine(Path.GetTempPath(),"CommerceFlowPrivateMailTests_"+Guid.NewGuid().ToString("N"));
    [Fact] public async Task Atomic_local_simulation_deduplicates_concurrent_write_and_rejects_changed_content()
    {
        var sink=new PrivateMailSink(_path);var mail=new DeliveryMail(Guid.NewGuid(),"private@example.test","sensitive-test",DateTimeOffset.UtcNow.AddMinutes(10));
        await Task.WhenAll(sink.WriteAsync(mail,default),sink.WriteAsync(mail,default));
        var path=Assert.Single(Directory.GetFiles(_path,"*.json"));
        Assert.Equal(mail,JsonSerializer.Deserialize<DeliveryMail>(await File.ReadAllTextAsync(path)));
        var original=await File.ReadAllTextAsync(path);
        await Assert.ThrowsAsync<IOException>(()=>sink.WriteAsync(mail with{Token="different"},default));
        Assert.Equal(original,await File.ReadAllTextAsync(path));Assert.Empty(Directory.GetFiles(_path,"*.tmp"));
    }
    [Fact] public async Task Expired_private_credentials_are_removed_but_live_and_unrecognized_files_are_preserved()
    {
        var sink=new PrivateMailSink(_path);var now=DateTimeOffset.UtcNow;
        var expired=new DeliveryMail(Guid.NewGuid(),"private@example.test","expired",now.AddSeconds(-1));
        var live=new DeliveryMail(Guid.NewGuid(),"private@example.test","live",now.AddMinutes(10));
        await sink.WriteAsync(expired,default);await sink.WriteAsync(live,default);
        var unrelated=Path.Combine(_path,"notes.json");await File.WriteAllTextAsync(unrelated,"unrecognized fixture");
        var orphan=Path.Combine(_path,Guid.NewGuid().ToString("N")+"."+Guid.NewGuid().ToString("N")+".tmp");
        await File.WriteAllTextAsync(orphan,"partial credential fixture");File.SetLastWriteTimeUtc(orphan,now.UtcDateTime.AddMinutes(-17));
        var active=Path.Combine(_path,Guid.NewGuid().ToString("N")+"."+Guid.NewGuid().ToString("N")+".tmp");
        await File.WriteAllTextAsync(active,"active fixture");
        await sink.PurgeExpiredAsync(now,default);
        Assert.False(File.Exists(orphan));Assert.True(File.Exists(active));
        Assert.False(File.Exists(Path.Combine(_path,expired.DeliveryId.ToString("N")+".json")));
        Assert.True(File.Exists(Path.Combine(_path,live.DeliveryId.ToString("N")+".json")));
        Assert.Equal("unrecognized fixture",await File.ReadAllTextAsync(unrelated));
    }
    public void Dispose()
    {
        var target=Path.GetFullPath(_path);
        if(!target.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
            !Path.GetFileName(target).StartsWith("CommerceFlowPrivateMailTests_",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture path.");
        if(Directory.Exists(target))Directory.Delete(target,true);
    }
}

