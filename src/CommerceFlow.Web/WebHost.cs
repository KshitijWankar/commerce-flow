using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using CommerceFlow.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace CommerceFlow.Web;

public static class WebHost
{
    public static WebApplication Build(string[] args, Action<IServiceCollection>? configure = null)
    {
        // Pin Web identity when the entry assembly is xUnit testhost; retain normal static asset mapping.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args=args, ApplicationName=typeof(WebHost).Assembly.GetName().Name });
        builder.Services.AddDataProtection().SetApplicationName("CommerceFlow.Web."+builder.Environment.EnvironmentName);
        builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()))
            .AddApplicationPart(typeof(Controllers.HomeController).Assembly);
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "__Host-CommerceFlow";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/Denied";
            options.Events.OnRedirectToLogin = context =>
            {
                var destination=context.RedirectUri;
                if(!HttpMethods.IsGet(context.Request.Method))
                    destination=Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString("/Account/Login","returnUrl",context.Request.Path.StartsWithSegments("/AdminManage")?"/Admin":"/Store/Cart");
                context.Response.Redirect(destination);return Task.CompletedTask;
            };
            options.Events.OnValidatePrincipal = async context =>
            {
                var token=context.Properties.GetTokenValue("access_token");
                try {
                    var account=token is null ? null : await context.HttpContext.RequestServices.GetRequiredService<AccountApi>().CurrentAsync(token,context.HttpContext.RequestAborted);
                    if(account is not null && account.Id.ToString()==context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value) return;
                } catch(System.Text.Json.JsonException) { } catch(HttpRequestException) { } catch(OperationCanceledException) when(!context.HttpContext.RequestAborted.IsCancellationRequested) { }
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync();
            };
            options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
            options.SlidingExpiration = false;
        });
        builder.Services.AddRateLimiter(options => { options.RejectionStatusCode=429; options.AddPolicy("accounts", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit=20, Window=TimeSpan.FromMinutes(1), QueueLimit=0 })); });
        builder.Services.AddAntiforgery(options => { options.Cookie.Name=".CommerceFlow.Antiforgery"; options.Cookie.HttpOnly=true; options.Cookie.SameSite=SameSiteMode.Strict; options.Cookie.SecurePolicy=builder.Environment.IsDevelopment()?CookieSecurePolicy.SameAsRequest:CookieSecurePolicy.Always; });
        builder.Services.AddAuthorization();
        builder.Services.AddScoped<AccountApi>();
        builder.Services.AddSingleton<BrowserTickets>();
        builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme).Configure<BrowserTickets>((options, tickets) => options.SessionStore=tickets);
        builder.Services.AddHttpClient<CatalogClient>(client =>
        {
            var address = builder.Configuration["CommerceApi:BaseUrl"] ??
                (builder.Environment.IsDevelopment() ? "https://localhost:7233/" :
                throw new InvalidOperationException("Configure CommerceApi:BaseUrl."));
            var uri = new Uri(address, UriKind.Absolute);
            if (uri.Scheme != Uri.UriSchemeHttps && !(builder.Environment.IsDevelopment() && uri.IsLoopback))
                throw new InvalidOperationException("The commerce API requires HTTPS.");
            client.BaseAddress = uri;
            client.Timeout = TimeSpan.FromSeconds(8);
        });
        configure?.Invoke(builder.Services);
        var app = builder.Build();
        if (!app.Environment.IsDevelopment()) { app.UseExceptionHandler("/Home/Error"); app.UseHsts(); }
        app.Use(async (context, next) =>
        {
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self'; style-src 'self'; script-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            await next();
        });
        app.UseHttpsRedirection();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapStaticAssets();
        app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();
        return app;
    }
}








