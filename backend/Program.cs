using Ledger.Data;
using Ledger.Middleware;
using Ledger.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://*:8080");

var conn = ConnectionStringResolver.Resolve(builder.Configuration);
builder.Services.AddDbContext<LedgerDbContext>(o => o.UseNpgsql(conn));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
// Singleton: ConnectionMultiplexer is thread-safe and must NOT be reconnected
// on every request scope.
builder.Services.AddSingleton<ICacheService, CacheService>();
builder.Services.AddScoped<ILedgerService, LedgerService>();
builder.Services.AddHostedService<OutboxWorker>();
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

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
    Exception? last = null;
    for (int i = 0; i < 40; i++)
    {
        try { await db.Database.MigrateAsync(); last = null; break; }
        catch (Exception ex) { last = ex; await Task.Delay(2000); }
    }
    if (last is not null) throw new InvalidOperationException("Migration failed", last);
}

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.MapOpenApi();
app.UseCors();
app.MapControllers();
app.MapGet("/health", async (LedgerDbContext db) =>
    Results.Ok(new { status = "healthy", database = await db.Database.CanConnectAsync() ? "up" : "down" }));

app.Run();

public partial class Program { }
