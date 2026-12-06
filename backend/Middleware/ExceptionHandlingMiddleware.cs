using System.Net;
using Ledger.Services;

namespace Ledger.Middleware;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (LedgerException ex)
        {
            await Write(ctx, ex.Status, new { error = ex.Code, message = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
            await Write(ctx, (int)HttpStatusCode.InternalServerError,
                new { error = "SERVER_ERROR", message = "An unexpected error occurred." });
        }
    }

    static async Task Write(HttpContext ctx, int status, object body)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsJsonAsync(body);
    }
}
