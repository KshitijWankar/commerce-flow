using System.Diagnostics;
namespace CommerceFlow.BrokerTests;
internal static class BrokerProcessControl
{
    public static async Task RunAsync(string verb)
    {
        if(verb is not ("pause" or "unpause" or "restart"))throw new ArgumentException("Unsupported fixture operation.");
        var project=Environment.GetEnvironmentVariable("CF_TEST_BROKER_PROJECT")??"";
        var container=Environment.GetEnvironmentVariable("CF_TEST_BROKER_CONTAINER")??"";
        if(!System.Text.RegularExpressions.Regex.IsMatch(project,"^cfphase8-[a-f0-9]{32}$")||container!=project+"-rabbitmq-1")throw new InvalidOperationException("Refusing to control an operator container.");
        var start=new ProcessStartInfo("docker"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add(verb);start.ArgumentList.Add(container);
        using var process=Process.Start(start)??throw new InvalidOperationException("Cannot start fixture Docker control.");
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));await process.WaitForExitAsync(deadline.Token);await output;await error;
        Assert.Equal(0,process.ExitCode);
    }
}
