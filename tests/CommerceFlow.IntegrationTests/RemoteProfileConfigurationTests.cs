using CommerceFlow.API;
namespace CommerceFlow.IntegrationTests;
public sealed class RemoteProfileConfigurationTests
{
    [Theory][InlineData("http")][InlineData("same-key")][InlineData("unknown")][InlineData("production")]
    public void Unsafe_or_unconfigured_remote_profiles_fail_closed_at_startup(string failure)
    {
        var key=NotificationTestSupport.Key();var service=failure=="same-key"?key:NotificationTestSupport.Key();
        Assert.Throws<InvalidOperationException>(()=>ApiHost.Build([
            "--environment",failure=="production"?"Production":"Development","--Jwt:SigningKey",key,
            "--ConnectionStrings:CommerceFlow",@"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowConfiguration;Integrated Security=true",
            "--Notifications:DeliveryProfile",failure=="unknown"?"Typo":"Remote","--Notifications:SigningKey",service,
            "--Notifications:BaseUrl",failure=="http"?"http://localhost:7244/":"https://localhost:7244/"
        ]));
    }
}

