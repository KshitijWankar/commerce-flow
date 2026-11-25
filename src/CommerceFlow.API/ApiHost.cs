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
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddControllers().AddApplicationPart(typeof(Controllers.CatalogController).Assembly);
        builder.Services.AddHealthChecks();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDataProtection().SetApplicationName("CommerceFlow.API." + builder.Environment.EnvironmentName);
        builder.Services.AddSingleton(TimeProvider.System);
        var tokens = new JwtAccessTokens(builder.Configuration);
        if (!builder.Environment.IsDevelopment() && !tokens.Configured)
            throw new InvalidOperationException("Configure Jwt:SigningKey using a secret provider.");
        builder.Services.AddSingleton(tokens);
        var connection = builder.Configuration.GetConnectionString("CommerceFlow");
        if (string.IsNullOrWhiteSpace(connection) && builder.Environment.IsDevelopment())
            connection = @"Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("Configure ConnectionStrings:CommerceFlow.");
        builder.Services.AddDbContextFactory<CommerceFlowDbContext>(options => options.UseSqlServer(connection));
        builder.Services.AddScoped<SqlInventoryReservations>();
        builder.Services.AddScoped<ICatalogQueries, SqlCatalogQueries>();
        builder.Services.AddScoped<IManagement, SqlManagement>();
        builder.Services.AddScoped<IAdministrationQueries, SqlAdministrationQueries>();
        builder.Services.AddScoped<ICommerce, SqlCommerce>();
        builder.Services.AddScoped<IAdminCommerce, SqlCommerce>();
        builder.Services.AddScoped<IAdminCustomers, AdminCustomers>();
        if (builder.Configuration.GetValue<bool?>("Commerce:EnableExpiryWorker") ?? true)
            builder.Services.AddHostedService<ReservationExpiryWorker>();
        builder.Services.AddScoped<IAccounts, IdentityAccounts>();
        builder.Services.AddScoped<IPasswordRecovery, PasswordRecovery>();
        if (builder.Environment.IsDevelopment())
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
        configureServices?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapHealthChecks("/health/live").AllowAnonymous();
        return app;
    }
}






