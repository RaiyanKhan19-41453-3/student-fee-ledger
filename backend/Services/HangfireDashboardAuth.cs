using Hangfire.Dashboard;

namespace Ledger.Services;

/// <summary>
/// Dashboard access: a configured token is required (header only - query strings
/// end up in access logs) when set, otherwise only loopback requests are allowed.
/// Never public by default.
/// </summary>
public sealed class HangfireDashboardAuth(IConfiguration config) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var http = context.GetHttpContext();
        var token = config["Hangfire:DashboardToken"]
                    ?? Environment.GetEnvironmentVariable("HANGFIRE_DASHBOARD_TOKEN");
        if (!string.IsNullOrWhiteSpace(token))
            return http.Request.Headers["X-Hangfire-Token"] == token;
        return http.Connection.RemoteIpAddress is null
               || System.Net.IPAddress.IsLoopback(http.Connection.RemoteIpAddress);
    }
}
