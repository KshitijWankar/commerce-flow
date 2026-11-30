using CommerceFlow.ServiceDefaults;
using CommerceFlow.Transport.RabbitMQ;
using CommerceFlow.Infrastructure.Distributed;
using CommerceFlow.Messaging;
using CommerceFlow.Application.Commerce;
using CommerceFlow.Infrastructure.Commerce;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Claims;
using System.Threading.RateLimiting;
using CommerceFlow.Application.Administration;
using CommerceFlow.Application.Catalog;
using CommerceFlow.Application.Identity;
using CommerceFlow.Contracts.Identity;
using CommerceFlow.Infrastructure.Administration;
using CommerceFlow.Infrastructure.Catalog;
using CommerceFlow.Infrastructure.Identity;
using CommerceFlow.Infrastructure.Persistence;
using CommerceFlow.API.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CommerceFlow.API;

public static class ApiHost
{
    public static WebApplication Build(string[] args, Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddCommerceDefaults("CommerceFlow.ordering");
        builder.AddCommerceApiDocumentation("ordering");
        builder.Services.AddSingleton(new CommerceFlow.Infrastructure.Notifications.NoticeProductionOptions { Enabled=builder.Configuration.GetValue<bool>("Notifications:CommerceEnabled") });
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddControllers().AddApplicationPart(typeof(Controllers.CatalogController).Assembly);
        builder.Services.AddHealthChecks();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDataProtection().SetApplicationName("CommerceFlow.API." + builder.Environment.EnvironmentName+(builder.Configuration["Commerce:ProcessingProfile"]=="Distributed"?".Distributed":""));
        builder.Services.AddSingleton(TimeProvider.System);
        if(builder.Configuration["Commerce:ProcessingProfile"]=="Distributed")
        {
            builder.Configuration["Jwt:Issuer"]??="CommerceFlow.Distributed";
            builder.Configuration["Jwt:Audience"]??="CommerceFlow.Distributed.ApiClients";
        }
        var tokens = new JwtAccessTokens(builder.Configuration);
        if (!builder.Environment.IsDevelopment() && !tokens.Configured)
            throw new InvalidOperationException("Configure Jwt:SigningKey using a secret provider.");
        builder.Services.AddSingleton(tokens);
        var connection = builder.Configuration.GetConnectionString("CommerceFlow");
        if (string.IsNullOrWhiteSpace(connection) && builder.Environment.IsDevelopment())
            connection = @"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Configure ConnectionStrings:CommerceFlow.");
        var profileName=builder.Configuration["Commerce:ProcessingProfile"]??"Atomic";
        if(profileName is not ("Atomic" or "Distributed"))throw new InvalidOperationException("Unknown commerce processing profile.");
        var distributed=profileName=="Distributed";
        if(distributed){DistributedSchema.Validate(connection);if(!tokens.Configured)throw new InvalidOperationException("Distributed commerce requires an explicit user signing key.");}
        else if(new[]{"CommerceFlowDistributed","CommerceFlowInventory","CommerceFlowPayments","CommerceFlowNotifications"}.Any(prefix=>new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connection).InitialCatalog.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("An Atomic host cannot write a Distributed database.");
        var reservationLifetime=builder.Configuration.GetValue<TimeSpan?>("Commerce:ReservationLifetime")??TimeSpan.FromMinutes(10);
        if(reservationLifetime<TimeSpan.FromSeconds(30)||reservationLifetime>TimeSpan.FromMinutes(10))throw new InvalidOperationException("ReservationLifetime must be between thirty seconds and ten minutes.");
        builder.Services.AddSingleton(new DistributedCheckoutOptions(reservationLifetime));
        if(distributed)OwnedCommerceServices.ValidateConfiguration(builder.Configuration);
        builder.Services.AddSingleton(new ProcessingProfile(distributed));
        builder.Services.AddScoped<IDistributedCommerce,DistributedCommerce>();
        builder.Services.AddHttpClient("owned-commerce");builder.Services.AddScoped<IOwnedCommerceServices,OwnedCommerceServices>();
        builder.Services.AddScoped<ICommerceConsumer<CommerceFlowDbContext>,OrderingConsumer>();
        builder.Services.AddScoped<ReliableConsumer<CommerceFlowDbContext>>();
        builder.Services.AddDbContextFactory<CommerceFlowDbContext>(options => options.UseSqlServer(connection));
        builder.Services.AddScoped<SqlInventoryReservations>();
        builder.Services.AddScoped<ICatalogQueries, SqlCatalogQueries>();
        builder.Services.AddScoped<IManagement, SqlManagement>();
        builder.Services.AddScoped<IAdministrationQueries, SqlAdministrationQueries>();
        builder.Services.AddScoped<ICommerce, SqlCommerce>();
        builder.Services.AddScoped<IAdminCommerce, SqlCommerce>();
        builder.Services.AddScoped<IAdminCustomers, AdminCustomers>();
        if (!distributed && (builder.Configuration.GetValue<bool?>("Commerce:EnableExpiryWorker") ?? true))
            builder.Services.AddHostedService<ReservationExpiryWorker>();
        builder.Services.AddScoped<IAccounts, IdentityAccounts>();
        builder.Services.AddScoped<IPasswordRecovery, PasswordRecovery>();
        var deliveryProfile=builder.Configuration["Notifications:DeliveryProfile"]??"Local";
        if(deliveryProfile=="Remote")
        {
            if(!builder.Environment.IsDevelopment())throw new InvalidOperationException("Remote recovery currently provides Development simulation only; configure a real production delivery adapter first.");
            var address=new Uri(builder.Configuration["Notifications:BaseUrl"]??throw new InvalidOperationException("Configure Notifications:BaseUrl."),UriKind.Absolute);
            if(address.Scheme!=Uri.UriSchemeHttps||address.UserInfo.Length>0||address.Query.Length>0||address.Fragment.Length>0)
                throw new InvalidOperationException("Remote credential delivery requires HTTPS without URL credentials, query or fragment.");
            builder.Services.AddSingleton<IDeliveryAccessToken>(new DeliveryAccessTokens(builder.Configuration));
            builder.Services.AddHttpClient<RemotePasswordResetDelivery>(client=>{client.BaseAddress=address;client.Timeout=TimeSpan.FromSeconds(3);});
            builder.Services.AddTransient<IPasswordResetDelivery>(services=>services.GetRequiredService<RemotePasswordResetDelivery>());
        }
        else if(deliveryProfile!="Local")throw new InvalidOperationException("Unknown delivery profile.");
        else if (builder.Environment.IsDevelopment())
            builder.Services.AddSingleton<IPasswordResetDelivery, DevelopmentPasswordResetDelivery>();
        else
            builder.Services.AddSingleton<IPasswordResetDelivery, UnconfiguredPasswordResetDelivery>();
        builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromMinutes(15));
        builder.Services.AddIdentityCore<CommerceUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 12;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<CommerceFlowDbContext>()
          .AddSignInManager().AddDefaultTokenProviders();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = tokens.ValidationParameters();
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var principal = context.Principal!;
                    if (!Guid.TryParse(principal.FindFirstValue("sub"), out var id) || id == Guid.Empty ||
                        principal.FindFirstValue("stamp") is not string stamp)
                    {
                        context.Fail("Invalid account.");
                        return;
                    }
                    var accounts = context.HttpContext.RequestServices.GetRequiredService<IAccounts>();
                    if (!await accounts.ValidateSessionAsync(id, stamp, principal.FindAll("role").Select(x => x.Value).ToArray()))
                        context.Fail("Session is no longer valid.");
                }
            };
        });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("Shop", policy => policy.RequireAuthenticatedUser().RequireRole(CommerceRoles.Customer));
            options.AddPolicy("FulfillOrders", policy => policy.RequireAuthenticatedUser().RequireRole(CommerceRoles.Administrator));
            options.AddPolicy(ManagementPolicies.Catalog, policy => policy.RequireAuthenticatedUser().RequireRole(CommerceRoles.Administrator));
            options.AddPolicy(ManagementPolicies.Inventory, policy => policy.RequireAuthenticatedUser().RequireRole(CommerceRoles.Administrator));
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("authentication", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        if(distributed)
        {
            builder.Services.AddHostedService<DistributedProfileGuard>();
            if(builder.Configuration.GetValue<bool?>("Messaging:Enabled")??true)
            {
                builder.Services.AddRabbitCommerce<CommerceFlowDbContext>("ordering",builder.Configuration["RabbitMQ:ConnectionUri"]??throw new InvalidOperationException("Configure RabbitMQ:ConnectionUri."));
                builder.Services.AddScoped<ICommerceMaintenance,OrderingMaintenance>();
                builder.Services.AddHostedService<CommerceMaintenanceWorker>();
            }
            else if(!builder.Environment.IsDevelopment())throw new InvalidOperationException("Messaging may only be disabled in Development test hosts.");
        }
        if(builder.Configuration.GetValue<bool>("Resilience:ReadPoliciesEnabled"))
        {
            builder.Services.AddTransient<SafeReadResilienceHandler>();
            builder.Services.AddHttpClient("owned-commerce").AddHttpMessageHandler<SafeReadResilienceHandler>();
        }
        if(builder.Configuration.GetValue<bool>("Observability:Enabled"))builder.Services.AddHostedService<CommerceFlow.Infrastructure.Monitoring.CommerceMetricWorker>();
        var cacheMode=builder.Configuration["Cache:Mode"]??"Disabled";
        if(cacheMode is not ("Disabled" or "Redis"))throw new InvalidOperationException("Unknown cache mode.");
        if(cacheMode=="Redis")
        {
            var options=new CommerceFlow.Infrastructure.Caching.ReadCacheOptions {
                Enabled=true,Namespace=(builder.Configuration["Cache:KeyNamespace"]??throw new InvalidOperationException("Configure a dataset-specific cache namespace."))+":"+builder.Environment.EnvironmentName+":"+profileName+":"+CommerceFlow.Infrastructure.Caching.CommerceReadCache.Digest(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connection).DataSource+"|"+new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connection).InitialCatalog)[..16],
                OperationTimeout=TimeSpan.FromMilliseconds(builder.Configuration.GetValue<int?>("Cache:OperationTimeoutMs")??150)};
            options.Validate();builder.Services.AddSingleton(options);
            var redis=StackExchange.Redis.ConfigurationOptions.Parse(builder.Configuration.GetConnectionString("Redis")??throw new InvalidOperationException("Configure Redis connection."));
            if(redis.EndPoints.Any(endpoint=>endpoint is System.Net.IPEndPoint ip?!System.Net.IPAddress.IsLoopback(ip.Address):endpoint is System.Net.DnsEndPoint dns&&!dns.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase))&&!redis.Ssl)
                throw new InvalidOperationException("Non-loopback Redis connections require TLS.");
            redis.AllowAdmin=false;
            redis.AbortOnConnectFail=false;redis.ConnectTimeout=500;redis.AsyncTimeout=500;redis.SyncTimeout=500;redis.ConnectRetry=0;
            builder.Services.AddStackExchangeRedisCache(o=>o.ConfigurationOptions=redis);
            builder.Services.AddSingleton<CommerceFlow.Infrastructure.Caching.CommerceReadCache>();
        }
        if (builder.Configuration.GetValue<bool>("Notifications:CommerceEnabled"))
        {
            builder.Services.AddSingleton(new DeliveryAccessTokens(builder.Configuration));
            builder.Services.AddHttpClient<CommerceFlow.Infrastructure.Notifications.NoticeDeliveryClient>((sp, client) => {
                var address = new Uri(builder.Configuration["Notifications:BaseUrl"] ?? throw new InvalidOperationException("Configure Notifications:BaseUrl."));
                if(address.Scheme!="https"||!string.IsNullOrEmpty(address.UserInfo)||address.AbsolutePath!="/"||!string.IsNullOrEmpty(address.Query)||!string.IsNullOrEmpty(address.Fragment))throw new InvalidOperationException("Notifications require a fixed HTTPS origin without credentials.");
                client.BaseAddress=address;client.Timeout=TimeSpan.FromSeconds(3);
            }).ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler{AllowAutoRedirect=false}).AddTypedClient((client,sp)=>new CommerceFlow.Infrastructure.Notifications.NoticeDeliveryClient(client,sp.GetRequiredService<DeliveryAccessTokens>().CreateScoped));
            builder.Services.AddHostedService<CommerceFlow.Infrastructure.Notifications.NoticeDispatchWorker>();
        }
        configureServices?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseCommercePrivacy();
        if(builder.Configuration.GetValue<bool>("GatewayForwarding:Enabled"))app.UseForwardedHeaders();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }
        app.Use(async (context,next)=>{
            var path=context.Request.Path.Value??"";
            var legacy=path.StartsWith("/api/v1/cart",StringComparison.OrdinalIgnoreCase)||path.StartsWith("/api/v1/orders",StringComparison.OrdinalIgnoreCase)||
                path.StartsWith("/api/v1/admin/orders",StringComparison.OrdinalIgnoreCase)||path.StartsWith("/api/v1/admin/inventory",StringComparison.OrdinalIgnoreCase)||path.StartsWith("/api/v1/admin/reports/dashboard",StringComparison.OrdinalIgnoreCase)||path.StartsWith("/api/v1/admin/reports/orders",StringComparison.OrdinalIgnoreCase)||path.StartsWith("/api/v1/admin/reports/inventory",StringComparison.OrdinalIgnoreCase);
            if(distributed&&legacy||!distributed&&path.StartsWith("/api/v2/commerce",StringComparison.OrdinalIgnoreCase))
            {await Results.Problem(statusCode:409,title:"This route belongs to the other commerce processing profile.").ExecuteAsync(context);return;}
            await next(context);
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapHealthChecks("/health/live").AllowAnonymous();
        if(distributed)app.MapGet("/api/v2/commerce/admin/health/ready",async(CommerceFlowDbContext db,IServiceProvider services,CancellationToken ct)=>
            (services.GetService<IMessageTransportHealth>()?.IsConnected??false)&&await db.Database.CanConnectAsync(ct)&&!(await db.Database.GetPendingMigrationsAsync(ct)).Any()
                ?Results.Ok(new{status="ready"}):Results.StatusCode(503)).RequireAuthorization("FulfillOrders");
        app.MapOpenApi().RequireAuthorization("FulfillOrders");
        return app;
    }
}






