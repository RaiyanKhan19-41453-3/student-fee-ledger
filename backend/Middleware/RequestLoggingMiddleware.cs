using System.Diagnostics;

namespace Ledger.Middleware;

/// <summary>
/// Structured request log with a correlation id: one line per request,
/// including failures, and the id is echoed to the client (X-Request-Id).
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var requestId = ctx.Request.Headers["X-Request-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requestId)) requestId = Guid.NewGuid().ToString("N");
        ctx.Response.Headers["X-Request-Id"] = requestId;

        var sw = Stopwatch.StartNew();
        using (logger.BeginScope(new Dictionary<string, object> { ["RequestId"] = requestId }))
        {
            try
            {
                await next(ctx);
            }
            finally
            {
                logger.LogInformation(
                    "HTTP {Method} {Path} -> {StatusCode} in {ElapsedMs} ms (request {RequestId})",
                    ctx.Request.Method, ctx.Request.Path.Value, ctx.Response.StatusCode,
                    sw.ElapsedMilliseconds, requestId);
            }
        }
    }
}
