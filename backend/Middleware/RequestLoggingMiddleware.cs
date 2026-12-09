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
        // Accept a client correlation id only in a safe shape (bounded ASCII token);
        // anything else (huge, spaces, punctuation) is replaced, so echoing it into
        // a response header and a log line can never break the response (an
        // unbounded id previously produced a 502 at the balancer).
        var supplied = ctx.Request.Headers["X-Request-Id"].FirstOrDefault();
        var requestId = supplied is { Length: >= 1 and <= 64 }
                        && supplied.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '-' or '_')
            ? supplied
            : Guid.NewGuid().ToString("N");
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
