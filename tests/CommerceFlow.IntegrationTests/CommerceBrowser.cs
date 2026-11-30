using System.Net;
using System.Text.RegularExpressions;

namespace CommerceFlow.IntegrationTests;

// An HTTP form driver, not a browser engine. Cookies are replayed manually only
// because isolated Kestrel test hosts use HTTP while application cookies are Secure.
internal sealed class CommerceBrowser(Uri address) : IDisposable
{
    private readonly HttpClient _client=new(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false }) { BaseAddress=address };
    private readonly Dictionary<string,string> _cookies=[];
    private void Capture(HttpResponseMessage response)
    {
        if(response.Headers.TryGetValues("Set-Cookie",out var values))
            foreach(var value in values)
            {
                var parts=value.Split(';')[0].Split('=',2);
                _cookies[parts[0]]=parts[1];
            }
        _client.DefaultRequestHeaders.Remove("Cookie");
        if(_cookies.Count>0) _client.DefaultRequestHeaders.Add("Cookie",string.Join("; ",_cookies.Select(x=>x.Key+"="+x.Value)));
    }
    public async Task<HttpResponseMessage> Get(string path)
    { var response=await _client.GetAsync(path); Capture(response); return response; }
    public async Task<string> Page(string path)
    {
        using var response=await Get(path);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
    public static string Field(string html,string name)
    {
        var match=Regex.Match(html,"<input\\b(?=[^>]*\\bname=\""+Regex.Escape(name)+"\")[^>]*>",RegexOptions.IgnoreCase);
        Assert.True(match.Success,"Missing form field: "+name);
        var value=Regex.Match(match.Value,"\\bvalue=\"([^\"]*)\"",RegexOptions.IgnoreCase);
        return WebUtility.HtmlDecode(value.Groups[1].Value);
    }
    public static string Form(string html,string action,Guid? resource=null)
    {
        var forms=Regex.Matches(html,"<form\\b[^>]*>.*?</form>",RegexOptions.Singleline|RegexOptions.IgnoreCase).Cast<Match>()
            .Where(x=>x.Value.Contains("/"+action,StringComparison.OrdinalIgnoreCase) && (resource is null || x.Value.Contains(resource.Value.ToString(),StringComparison.OrdinalIgnoreCase))).ToArray();
        return Assert.Single(forms).Value;
    }

    public async Task<HttpResponseMessage> Submit(string html,string path,Dictionary<string,string> fields)
    {
        fields["__RequestVerificationToken"]=Field(html,"__RequestVerificationToken");
        var response=await _client.PostAsync(path,new FormUrlEncodedContent(fields)); Capture(response); return response;
    }
    public async Task<HttpResponseMessage> PostWithoutToken(string path,Dictionary<string,string> fields)
    {var response=await _client.PostAsync(path,new FormUrlEncodedContent(fields));Capture(response);return response;}
    public async Task RegisterAndLogin()
    {
        var email=Guid.NewGuid().ToString("N")+"@example.test";
        var password="DemoOnly!"+Guid.NewGuid().ToString("N")+"a9";
        using var registration=await Submit(await Page("/Account/Register"),"/Account/Register",
            new() { ["Email"]=email,["Password"]=password,["ConfirmPassword"]=password });
        Assert.Equal(HttpStatusCode.Redirect,registration.StatusCode);
        using var login=await Submit(await Page("/Account/Login"),"/Account/Login",new() { ["Email"]=email,["Password"]=password });
        Assert.Equal(HttpStatusCode.Redirect,login.StatusCode);
    }
    public void Dispose()=>_client.Dispose();
}


