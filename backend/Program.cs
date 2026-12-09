using Ledger.Data;
using Ledger.Middleware;
using Ledger.Services;
using Ledger.Services.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://*:8080");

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
     .AllowAnyMethod().AllowAnyHeader().WithExposedHeaders("X-Request-Id", "X-Total-Count", "X-Payments-Total-Count")));
// Singleton: ConnectionMultiplexer is thread-safe and must NOT be reconnected
// on every request scope.
builder.Services.AddSingleton<ICacheService, CacheService>();
builder.Services.AddScoped<ILedgerService, LedgerService>();
builder.Services.AddSingleton<RabbitConnection>();
builder.Services.AddHostedService<RabbitTopology>();
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddHostedService<NotificationConsumer>();
builder.Services.AddControllers();
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(o =>
{
    // One error shape for the whole API: { error, message }.
    o.InvalidModelStateResponseFactory = ctx =>
    {
        var first = ctx.ModelState.Values.SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
        return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(
            new { error = "VALIDATION", message = first ?? "Invalid input." });
    };
});
builder.Services.AddOpenApi();

var app = builder.Build();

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

app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.MapOpenApi();
app.UseCors();
app.MapControllers();
app.MapGet("/health", async (LedgerDbContext db, ICacheService cache) =>
{
    var database = await db.Database.CanConnectAsync();
    var redis = await cache.PingAsync();
    return Results.Ok(new
    {
        status = database ? "healthy" : "degraded",
        database = database ? "up" : "down",
        redis = redis ? "up" : "down"
    });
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
