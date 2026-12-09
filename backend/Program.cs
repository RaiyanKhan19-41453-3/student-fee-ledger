using Ledger.Data;
using Ledger.Middleware;
using Ledger.Services;
using Ledger.Services.Messaging;
using Ledger.Hubs;
using StackExchange.Redis;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.PostgreSql;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://*:8080");

// Host-header allowlist instead of "*": ALLOWED_HOSTS env wins, then appsettings.
var allowedHosts = Environment.GetEnvironmentVariable("ALLOWED_HOSTS")
                   ?? builder.Configuration["AllowedHosts"] ?? "localhost;127.0.0.1";
builder.WebHost.UseSetting("AllowedHosts", allowedHosts);

// Structured JSON logs outside development (correlation id comes from the middleware).
builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment()) builder.Logging.AddConsole();
else builder.Logging.AddJsonConsole();

var conn = ConnectionStringResolver.Resolve(builder.Configuration);
builder.Services.AddDbContext<LedgerDbContext>(o => o.UseNpgsql(conn));

// Browser origins: localhost/127.0.0.1 by default (the assignment runs locally);
// set CORS_ORIGINS (comma separated) for a deployed frontend.
var corsOrigins = (Environment.GetEnvironmentVariable("CORS_ORIGINS")
                   ?? builder.Configuration["Cors:AllowedOrigins"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    // Browsers send an origin without a trailing slash; normalize so a copied
    // URL like "https://app.example.com/" still matches.
    .Select(o => o.TrimEnd('/')).ToArray();
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.SetIsOriginAllowed(origin =>
        corsOrigins.Length > 0
            ? corsOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)
            : Uri.TryCreate(origin, UriKind.Absolute, out var u)
              && (u.Host is "localhost" or "127.0.0.1" or "::1"))
     .AllowAnyMethod().AllowAnyHeader().AllowCredentials().WithExposedHeaders("X-Request-Id", "X-Total-Count", "X-Payments-Total-Count")));
// Singleton: ConnectionMultiplexer is thread-safe and must NOT be reconnected
// on every request scope.
builder.Services.AddSingleton<ICacheService, CacheService>();
builder.Services.AddSingleton<INotificationSender, LogNotificationSender>();
builder.Services.AddScoped<ISetupService, SetupService>();
builder.Services.AddScoped<IEnrollmentService, EnrollmentService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IOpsService, OutboxOpsService>();
builder.Services.AddScoped<ILedgerService, LedgerService>();
builder.Services.AddSingleton<RabbitConnection>();
builder.Services.AddHostedService<RabbitTopology>();
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddHostedService<NotificationConsumer>();
builder.Services.AddScoped<MaintenanceJobs>();
// Persistent scheduling lives in the same PostgreSQL database.
builder.Services.AddHangfire(cfg => cfg
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(conn)));
builder.Services.AddHangfireServer(o => o.WorkerCount = 2);
builder.Services.AddControllers();
// Strict JSON numbers: the web defaults silently accept quoted numbers ("100"
// for a Taka amount). Money fields must arrive as JSON numbers, like every
// client we ship already sends.
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);
builder.Services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o =>
    o.JsonSerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(o =>
{
    // One error shape for the whole API: { error, message }.
    o.InvalidModelStateResponseFactory = ctx =>
    {
        var first = ctx.ModelState.Values.SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
        // Binding failures (e.g. a decimal sent for a whole-Taka long) surface as
        // "The req field is required." - meaningless to a cashier. Say what to fix.
        if (first is null || first.Contains("req field is required", StringComparison.OrdinalIgnoreCase))
            first = "Invalid input. Check that amounts are whole numbers and all required fields are present.";
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(
            new { error = "VALIDATION", message = first });
    };
});
// Real-time notifications. The Redis backplane is what lets several API
// instances deliver to each other's connected clients.
var signalR = builder.Services.AddSignalR();
// REDIS_URL (env) beats the appsettings default, matching ConnectionStringResolver's
// env-first precedence for the database. (Configuration["Redis:ConnectionString"]
// alone would always return the appsettings localhost value when REDIS_URL is set.)
var backplaneConfig = Environment.GetEnvironmentVariable("REDIS_URL")
                      ?? builder.Configuration["Redis:ConnectionString"];
string? backplaneError = null;
if (!string.IsNullOrWhiteSpace(backplaneConfig))
{
    // Resilient scale-out: register the backplane whenever Redis is configured,
    // with AbortOnConnectFail=false. The multiplexer then connects in the
    // background and reconnects automatically after an outage - no one-time
    // startup probe whose negative result would silently pin this instance to
    // single-instance SignalR until restart. A malformed connection string is
    // a config error: logged loudly after Build (below) and startup continues.
    try
    {
        // Round-trip through ConfigurationOptions so abortConnect=False (and a
        // short connect timeout) are baked into the string the backplane parses:
        // its multiplexer then connects in the background and reconnects after
        // an outage instead of throwing on a dead Redis at startup.
        var backplaneOptions = ConfigurationOptions.Parse(backplaneConfig);
        backplaneOptions.AbortOnConnectFail = false;
        backplaneOptions.ConnectTimeout = 1000;
        signalR.AddStackExchangeRedis(backplaneOptions.ToString(true),
            o => o.Configuration.ChannelPrefix = RedisChannel.Literal("ledger"));
    }
    catch (Exception ex)
    {
        backplaneError = ex.Message;
    }
}
// Observability: traces and metrics over OTLP when an endpoint is set;
// console traces in development otherwise.
var otel = builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("student-fee-ledger"))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource("Npgsql")
        .AddSource("RabbitMQ.Client.Publisher", "RabbitMQ.Client.Consumer")
        .AddSource(LedgerMetrics.SourceName))
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddRuntimeInstrumentation()
        .AddMeter(LedgerMetrics.MeterName));
var otlpEndpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
if (!string.IsNullOrWhiteSpace(otlpEndpoint))
{
    otel.WithTracing(t => t.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint)));
    otel.WithMetrics(m => m.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint)));
}
// Prometheus pull endpoint is opt-in (the observability compose profile sets this);
// with it off, no /metrics route exists and nothing changes.
var prometheusEnabled = Environment.GetEnvironmentVariable("OTEL_PROMETHEUS_ENABLED") == "true";
if (prometheusEnabled) otel.WithMetrics(m => m.AddPrometheusExporter());
builder.Services.AddOpenApi();

var app = builder.Build();
if (backplaneError is not null)
    app.Logger.LogError("SignalR Redis backplane NOT configured ({Error}); this instance will not scale out. Fix Redis:ConnectionString/REDIS_URL and restart.", backplaneError);

// A deployment that runs migrations as a separate step can use --migrate-only
// and set RUN_MIGRATIONS=false on the app instances. Locally nothing changes.
var migrateOnly = args.Contains("--migrate-only");
if (migrateOnly || Environment.GetEnvironmentVariable("RUN_MIGRATIONS") is not "false")
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
    Exception? last = null;
    for (int i = 0; i < 40; i++)
    {
        try { await db.Database.MigrateAsync(); last = null; break; }
        catch (Exception ex) { last = ex; await Task.Delay(2000); }
    }
    if (last is not null) throw new InvalidOperationException("Migration failed", last);
}
if (migrateOnly) return;

try
{
    // Service-based API: the static RecurringJob facade is not initialised yet here.
    using var hangfireScope = app.Services.CreateScope();
    var recurring = hangfireScope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
    recurring.AddOrUpdate<MaintenanceJobs>("outbox-retention", j => j.PurgeOutbox(), Cron.Hourly);
    recurring.AddOrUpdate<MaintenanceJobs>("receipt-integrity", j => j.CheckReceiptIntegrity(), "*/15 * * * *");
    recurring.AddOrUpdate<MaintenanceJobs>("notification-dispatch", j => j.DispatchNotifications(), Cron.Minutely);
    recurring.AddOrUpdate<MaintenanceJobs>("notification-retention", j => j.PurgeNotifications(), Cron.Daily);
}
catch (Exception ex) { app.Logger.LogError(ex, "Could not register recurring jobs - scheduled maintenance will NOT run until this is fixed and the instance restarted"); }

app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = [new HangfireDashboardAuth(app.Configuration)],
});
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
// The OpenAPI document is a development aid, not a public production endpoint.
if (app.Environment.IsDevelopment()) app.MapOpenApi();
if (prometheusEnabled) app.MapPrometheusScrapingEndpoint("/metrics");
app.UseCors();
app.MapControllers();
app.MapHub<LedgerHub>("/hubs/ledger");
app.MapGet("/health", async (LedgerDbContext db, ICacheService cache) =>
{
    var database = await db.Database.CanConnectAsync();
    var redis = await cache.PingAsync();
    var body = new
    {
        status = database ? "healthy" : "degraded",
        database = database ? "up" : "down",
        redis = redis ? "up" : "down"
    };
    // A database outage is not healthy: say so in the status code, not just the body.
    // (Redis alone stays 200: it is only a cache.)
    return database ? Results.Ok(body) : Results.Json(body, statusCode: 503);
});
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
// Readiness: can this pod serve traffic? Redis is only a cache, so it must
// not make the pod unready, but PostgreSQL must be reachable.
app.MapGet("/health/ready", async (LedgerDbContext db) =>
{
    var database = await db.Database.CanConnectAsync();
    return database
        ? Results.Ok(new { status = "ready", database = "up" })
        : Results.Json(new { status = "not-ready", database = "down" }, statusCode: 503);
});

app.Run();

public partial class Program { }
