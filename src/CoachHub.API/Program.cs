using CoachHub.API.Auditing;
using CoachHub.API.Auth;
using CoachHub.API.Common.Errors;
using CoachHub.API.Common.Hosting;
using CoachHub.API.Common.Localization;
using CoachHub.Application;
using CoachHub.Application.Auditing;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Infrastructure;
using CoachHub.Infrastructure.Auth;
using CoachHub.Infrastructure.Media;
using CoachHub.Infrastructure.Persistence;
using CoachHub.Infrastructure.Security;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddCoachHubAuthentication(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.Configure<ForwardedHeadersOptions>(options => ReverseProxy.Configure(options, builder.Configuration));
builder.Services.AddScoped<IAuditActorAccessor, HttpAuditActorAccessor>();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddSingleton<TimeProvider, ReaderTimeProvider>();
// P14: live chat and notifications over SignalR; the publisher replaces Infrastructure's no-op one.
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSingleton<Microsoft.AspNetCore.SignalR.IUserIdProvider, CoachHub.API.Realtime.SubjectUserIdProvider>();
builder.Services.AddSingleton<CoachHub.Application.Notifications.IRealtimePublisher, CoachHub.API.Realtime.SignalRRealtimePublisher>();
// Enums travel as names (each enum also declares this itself, so tests and clients agree).
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("authentication", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Every open tab refreshes about every 15 minutes, and each new tab once at start-up, so this
    // is looser than sign-in. Replays are caught by rotation, not by the limit.
    options.AddPolicy("session-refresh", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // The branded login page loads its brand, logo and favicon on every visit; images are cached.
    options.AddPolicy("branding", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Each readiness probe asks the database; a load balancer probes a few times a minute.
    options.AddPolicy("readiness", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});
builder.Services.AddOpenApi();
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
// Every problem response is written in the request's language (P19).
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    ProblemLocalization.Apply(context.ProblemDetails, CoachHub.Application.Common.Localization.UiCulture.Current));
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var app = builder.Build();

// P23: refuse a runtime with the SignalR advisory outside Development and Testing.
RuntimeRequirement.Enforce(app.Environment, app.Logger);
DeploymentSettings.Enforce(app.Configuration, app.Environment, app.Logger);
KeyProtection.WarnIfUnencrypted(app.Configuration, app.Environment, app.Logger);
// Only with the FileSystem provider: stops the start when uploaded files would be lost or refused.
if (app.Services.GetService<MediaFolder>() is { } mediaFolder)
{
    mediaFolder.Prepare();
    mediaFolder.UseForUploadBuffers();
}

// First, so rate limits, HTTPS redirection and secure cookies see the real client behind a trusted proxy.
app.UseForwardedHeaders();
// Before the exception handler, so error responses are written in the request's language (P19).
app.UseUiLanguage();
app.UseExceptionHandler();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}
else
{
    app.MapOpenApi();
}

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.XFrameOptions = "DENY";
        context.Response.Headers.Append("Referrer-Policy", "no-referrer");
        // The web app's files carry their own policy (WebAppHosting); everything else is data, not a page.
        if (string.IsNullOrEmpty(context.Response.Headers.ContentSecurityPolicy))
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
        context.Response.Headers.Append("Permissions-Policy", "camera=(), geolocation=(), microphone=()");

        // API responses carry client data (health, photos, finances): never cached unless the endpoint opts in, as
        // the public brand images do (P18; it used to cover only /auth and /me).
        if (string.IsNullOrEmpty(context.Response.Headers.CacheControl))
        {
            context.Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
            context.Response.Headers.Pragma = "no-cache";
        }

        return Task.CompletedTask;
    });

    await next();
});

app.UseHttpsRedirection();
app.UseWebApp();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<CoachHub.API.Realtime.RealtimeHub>(CoachHub.API.Realtime.RealtimeHub.Path);
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }))
    .WithName("Health")
    .WithTags("Platform");
// Readiness, for the load balancer and the release check. It names no cause; that goes to the log. "degraded" still
// takes traffic, but someone should look: the space for uploaded files runs low (MediaSpace).
app.MapGet("/health/ready", async (DatabaseReadiness database, IServiceProvider services, CancellationToken cancellationToken) =>
        await database.IsReadyAsync(cancellationToken)
            ? Results.Ok(new { status = services.GetService<MediaSpace>()?.IsLow == true ? "degraded" : "ready" })
            : Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable))
    .RequireRateLimiting("readiness")
    .WithName("Ready")
    .WithTags("Platform");

await using (var scope = app.Services.CreateAsyncScope())
{
    var bootstrapper = scope.ServiceProvider.GetRequiredService<AdminBootstrapper>();
    await bootstrapper.InitializeAsync();
}

app.Run();

public partial class Program;
