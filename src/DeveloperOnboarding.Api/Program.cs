using System.Net;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Controllers;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Api.Services.Notifications;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// The client address is read from a reverse proxy only when the proxy is trusted: loopback by default,
// plus any address listed in ForwardedHeaders:KnownProxies. Without this all users share one sign-in limit.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>())
    {
        options.KnownProxies.Add(IPAddress.Parse(proxy));
    }
});
builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = ValidationResponses.Create);
builder.Services.Configure<OnboardingPolicy>(builder.Configuration.GetSection("Onboarding"));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddHttpContextAccessor();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Developer Onboarding Automation API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
builder.Services.AddScoped<IUnitOfWork, EfUnitOfWork>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddSingleton<RegistrationPolicy>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<IAuditActor, HttpAuditActor>();
builder.Services.AddScoped<AuditService>();
builder.Services.Configure<AccountOptions>(builder.Configuration.GetSection("Accounts"));
builder.Services.AddScoped<AccountLinkService>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddSingleton<SecretLinks>();
builder.Services.AddScoped<DeveloperService>();
builder.Services.AddScoped<ProjectAccess>();
builder.Services.AddScoped<ProjectService>();
builder.Services.AddScoped<ProjectAssignmentService>();
builder.Services.AddScoped<ProjectRepositoryService>();
builder.Services.AddScoped<RequirementService>();
builder.Services.AddScoped<TemplateService>();
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("DeveloperOnboarding");
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
    // File-system keys are otherwise stored as plain XML. DPAPI ties them to this Windows account.
    if (OperatingSystem.IsWindows())
    {
        dataProtection.ProtectKeysWithDpapi();
    }
}

builder.Services.AddScoped<EnvironmentVariableService>();
builder.Services.AddScoped<DeviceService>();
builder.Services.AddScoped<EnvironmentService>();
builder.Services.AddScoped<PlanInputLoader>();
builder.Services.AddScoped<PlanService>();
builder.Services.AddScoped<TaskQueryService>();
builder.Services.AddScoped<TaskApprovalService>();
builder.Services.AddScoped<TaskAnalysisService>();
builder.Services.AddScoped<TaskExpiryService>();
builder.Services.AddScoped<TaskDispatchService>();
builder.Services.AddScoped<TaskResultService>();
builder.Services.AddScoped<RestartResumeService>();
builder.Services.AddSingleton<AgentPackage>();
builder.Services.AddScoped<OnboardingProgressService>();
builder.Services.AddScoped<ProjectChangeService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<AIService>();
builder.Services.AddScoped<OffboardingService>();
builder.Services.Configure<MonitoringOptions>(builder.Configuration.GetSection("Monitoring"));
builder.Services.AddScoped<MonitoringService>();
builder.Services.AddHostedService<MonitoringWorker>();
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection("Gemini"));
builder.Services.AddSingleton<GeminiCircuitBreaker>();
builder.Services.AddHttpClient<IGenerativeClient, GeminiClient>();

builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<EmailLogService>();
builder.Services.AddSingleton<LocalMailer>();
builder.Services.AddScoped<EmailDispatcher>();
builder.Services.AddHttpClient(nameof(MailerClient), client => client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddSingleton<IEmailSender, MailerClient>();
builder.Services.AddHostedService<EmailDispatchWorker>();

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException("Set Jwt:Key (at least 32 bytes) using user secrets or the Jwt__Key environment variable.");
}

// These keys were previously committed to the repository and must never sign tokens again.
string[] exposedJwtKeys =
[
    "ReplaceThisDevelopmentKeyWithALongerSecretValue123!",
    "LocalDevelopmentOnlyKey-ReplaceOutsideDevelopment-0123456789"
];
if (exposedJwtKeys.Contains(jwtKey))
{
    throw new InvalidOperationException("Jwt:Key was previously published in the repository. Set a new key using user secrets or the Jwt__Key environment variable.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.NameIdentifier
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                context.Token = SessionCookie.Read(context.Request);
                return Task.CompletedTask;
            },
            // Deactivated accounts and signed-out sessions lose access immediately, even with an unexpired token.
            OnTokenValidated = async context =>
            {
                var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionService>();
                var user = await sessions.FindActiveUserAsync(context.Principal);
                if (user is null)
                {
                    context.Fail("The session is no longer valid.");
                }
                else if (user.MustChangePassword)
                {
                    context.HttpContext.Items[PasswordChangeGate.RequiredItem] = true;
                }
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                var message = context.AuthenticateFailure switch
                {
                    SecurityTokenExpiredException => "Your session has expired. Sign in again.",
                    not null => "Your session has ended. Sign in again.",
                    null => "Authentication is required."
                };
                await context.Response.WriteAsJsonAsync(new { message });
            },
            OnForbidden = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { message = "You do not have permission to perform this action." });
            }
        };
    })
    .AddScheme<AuthenticationSchemeOptions, DeviceAuthenticationHandler>(DeviceAuthenticationHandler.SchemeName, _ => { });

// Every endpoint requires a signed-in user unless it opts out.
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

var permitsPerMinute = builder.Configuration.GetValue("RateLimiting:CredentialPermitsPerMinute", 10);
var analysisPerMinute = builder.Configuration.GetValue("RateLimiting:AnalysisPermitsPerMinute", 30);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
        await context.HttpContext.Response.WriteAsJsonAsync(new { message = "Too many attempts. Wait a minute and try again." }, token);
    options.AddPolicy(RateLimits.Credentials, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permitsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy(RateLimits.Analysis, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = analysisPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
    options.AddPolicy("Frontend", policy => policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

var accounts = app.Services.GetRequiredService<IOptions<AccountOptions>>().Value;
var email = app.Services.GetRequiredService<IOptions<EmailOptions>>().Value;
if (accounts.RequireEmailVerification && !email.CanSendLinks)
{
    throw new InvalidOperationException("Set Email:AppUrl when Accounts:RequireEmailVerification is true, so self-registration cannot skip email verification.");
}

using (var scope = app.Services.CreateScope())
{
    await DbSeeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), app.Configuration, app.Environment);
}

app.UseForwardedHeaders();
app.UseSecurityHeaders();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// The published build carries the React app in wwwroot; in development Vite serves it instead.
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors("Frontend");
app.UseAuthentication();
app.UsePasswordChangeGate();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
// Unknown API paths stay 404 instead of returning the React page.
app.Map("/api/{**path}", () => Results.NotFound(new { message = "Not found." })).AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();
app.Run();

public partial class Program
{
}
