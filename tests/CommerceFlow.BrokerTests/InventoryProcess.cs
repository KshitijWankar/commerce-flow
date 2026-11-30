using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
namespace CommerceFlow.BrokerTests;
internal sealed class InventoryProcess: IAsyncDisposable
{
    private readonly string _root=Path.Combine(Path.GetTempPath(),"CommerceFlowWorkerProcess_"+Guid.NewGuid().ToString("N"));
    private Process? _process;private Task<string>? _output;private Task<string>? _error;
    public int Id=>_process!.Id;
    public static async Task<InventoryProcess> Start(WorkflowHarness harness)
    {
        var child=new InventoryProcess();
        try{await child.StartAsync(harness);return child;}catch{await child.DisposeAsync();throw;}
    }
    private async Task StartAsync(WorkflowHarness h)
    {
        if(OperatingSystem.IsWindows())
        {
            var info=Directory.CreateDirectory(_root);var security=new DirectorySecurity();security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));info.SetAccessControl(security);
        }
        else Directory.CreateDirectory(_root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        var password=h.ProcessTlsMaterial.Password;var certPath=Path.Combine(_root,"fixture.pfx");
        var pfx=h.ProcessTlsMaterial.CopyEncryptedPkcs12();
        try{await File.WriteAllBytesAsync(certPath,pfx);}finally{CryptographicOperations.ZeroMemory(pfx);}
        var repository=new DirectoryInfo(AppContext.BaseDirectory);while(repository is not null&&!File.Exists(Path.Combine(repository.FullName,"CommerceFlow.sln")))repository=repository.Parent;
        Assert.NotNull(repository);var dll=Path.Combine(repository.FullName,"src","CommerceFlow.Inventory.API","bin","Debug","net10.0","CommerceFlow.Inventory.API.dll");Assert.True(File.Exists(dll));
        var start=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(dll)!,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add(dll);start.ArgumentList.Add("--environment");start.ArgumentList.Add("Development");start.ArgumentList.Add("--urls");start.ArgumentList.Add(h.InventoryEndpoint.ToString());
        start.ArgumentList.Add("--Logging:EventLog:LogLevel:Default");start.ArgumentList.Add("None");
        foreach(var key in start.Environment.Keys.Where(x=>x.StartsWith("CF_",StringComparison.Ordinal)||x.StartsWith("Services__",StringComparison.Ordinal)||x.StartsWith("ConnectionStrings__",StringComparison.Ordinal)||x=="RabbitMQ__ConnectionUri"||x=="Jwt__SigningKey"||x.StartsWith("Notifications__",StringComparison.Ordinal)||x.StartsWith("CommerceFlowAdmin__",StringComparison.Ordinal)).ToArray())start.Environment.Remove(key);
        start.Environment["ConnectionStrings__Inventory"]=h.Sql.Inventory.Connection;start.Environment["Services__inventory__SigningKey"]=h.InventoryKey;
        start.Environment["RabbitMQ__ConnectionUri"]=h.Rabbit.UriFor("inventory");start.Environment["Kestrel__Certificates__Default__Path"]=certPath;start.Environment["Kestrel__Certificates__Default__Password"]=password;
        start.Environment["Messaging__Enabled"]="true";
        _process=Process.Start(start)??throw new InvalidOperationException("Inventory fixture process could not start.");_output=_process.StandardOutput.ReadToEndAsync();_error=_process.StandardError.ReadToEndAsync();
        using var client=new HttpClient(new HttpClientHandler{ServerCertificateCustomValidationCallback=(_,actual,_,_)=>actual is not null&&actual.RawData.SequenceEqual(h.ProcessCertificate.RawData)}){BaseAddress=h.InventoryEndpoint,Timeout=TimeSpan.FromSeconds(2)};
        await WorkflowHarness.Eventually(async()=>{
            if(_process.HasExited)throw new InvalidOperationException("Inventory fixture exited before liveness; inspect the independent startup configuration.");
            try{using var ready=await client.GetAsync("health/live");return ready.IsSuccessStatusCode;}catch(HttpRequestException){return false;}catch(TaskCanceledException){return false;}
        });
    }
    public async Task KillAsync()
    {
        if(_process is not null&&!_process.HasExited){_process.Kill(true);await _process.WaitForExitAsync();}
    }
    public async ValueTask DisposeAsync()
    {
        await KillAsync();
        var output=_output is null?"":await _output;var error=_error is null?"":await _error;
        try
        {
            var evidence=Environment.GetEnvironmentVariable("CF_TEST_PROCESS_ARTIFACTS");
            if(evidence is not null&&_process is not null)
            {
                var repository=new DirectoryInfo(AppContext.BaseDirectory);while(repository is not null&&!File.Exists(Path.Combine(repository.FullName,"CommerceFlow.sln")))repository=repository.Parent;
                Assert.NotNull(repository);var target=FixtureEvidence.WorkerDirectory(repository.FullName,evidence);
                Directory.CreateDirectory(target);
                await File.WriteAllTextAsync(Path.Combine(target,$"inventory-{_process.Id}.log"),$"ProcessId={_process.Id}; ExitCode={_process.ExitCode}{Environment.NewLine}{output}{Environment.NewLine}{error}");
            }
        }
        finally
        {
            _process?.Dispose();
            var resolved=Path.GetFullPath(_root);var parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if(Path.GetDirectoryName(resolved)!=parent||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(resolved),"^CommerceFlowWorkerProcess_[a-f0-9]{32}$"))throw new InvalidOperationException("Unsafe private process fixture cleanup.");
            var path=Path.Combine(resolved,"fixture.pfx");if(File.Exists(path))File.Delete(path);if(Directory.Exists(resolved))Directory.Delete(resolved,false);
        }
    }
}
