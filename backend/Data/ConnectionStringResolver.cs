using Npgsql;

namespace Ledger.Data;

/// <summary>
/// Resolves the PostgreSQL connection string from configuration.
///
/// Precedence: an explicitly set ConnectionStrings__DefaultConnection env var
/// (used by docker-compose and the tests), then DATABASE_URL, then appsettings.
/// DATABASE_URL is supported as a postgres:// URI as well as a key-value string.
/// </summary>
public static class ConnectionStringResolver
{
    public static string Resolve(IConfiguration config)
    {
        var raw =
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Database connection string is not configured.");
        return Normalize(raw);
    }

    /// <summary>Converts a postgres:// URI into an Npgsql key-value string; anything else passes through.</summary>
    public static string Normalize(string raw)
    {
        var value = raw.Trim();
        if (!value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            && !value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            return value;

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : ""
        };

        // Preserve standard URL options such as ?sslmode=require.
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            // Option names can be URL-encoded too, e.g. Maximum%20Pool%20Size.
            try { builder[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : ""; }
            catch (ArgumentException) { /* unknown option: ignore rather than crash */ }
        }
        return builder.ConnectionString;
    }
}
