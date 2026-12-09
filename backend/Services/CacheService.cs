using System.Text.Json;
using Ledger.Dtos;
using StackExchange.Redis;

namespace Ledger.Services;

public interface ICacheService
{
    Task<(string Version, List<BranchResponse>? Value)> GetBranchesAsync();
    Task SetBranchesAsync(string version, List<BranchResponse> value);
    Task<(string Version, List<ProgramResponse>? Value)> GetProgramsAsync();
    Task SetProgramsAsync(string version, List<ProgramResponse> value);
    Task InvalidateSetupAsync();
    Task<bool> PingAsync();
}

/// <summary>
/// Redis is used for read-heavy setup data (branches, programs). Collection reports are
/// deliberately not cached: invalidating them after a concurrent payment has a race window
/// that could serve a stale financial report. Cache misses are transparent.
/// </summary>
public sealed class CacheService : ICacheService
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly ConnectionMultiplexer? _redis;
    readonly ILogger<CacheService> _logger;

    public CacheService(IConfiguration config, ILogger<CacheService> logger)
    {
        _logger = logger;
        try
        {
            // REDIS_URL (env) beats the appsettings default (same precedence as the
            // database resolver); Redis__ConnectionString still arrives via config
            // when REDIS_URL is unset, e.g. in the app compose stack.
            var url = Environment.GetEnvironmentVariable("REDIS_URL")
                      ?? config["Redis:ConnectionString"]
                      ?? "localhost:6379";
            var options = ConfigurationOptions.Parse(url);
            // Do not die (or stay dead) when Redis is briefly unavailable:
            // the multiplexer reconnects on its own, and callers degrade to DB.
            options.AbortOnConnectFail = false;
            // Short timeouts: a missing Redis must degrade quickly, not stall requests.
            options.ConnectTimeout = 500;
            options.ConnectRetry = 1;
            options.AsyncTimeout = 500;
            _redis = ConnectionMultiplexer.Connect(options);
            // Invalidations that happen while Redis is down are lost. After a
            // reconnect, drop our keys so stale setup data can never be served.
            _redis.ConnectionRestored += (_, _) => _ = Task.Run(async () =>
            {
                try
                {
                    await InvalidateAsync(KeyPrefix + "branches:");
                    await InvalidateAsync(KeyPrefix + "programs:");
                }
                catch (Exception ex) { _logger.LogDebug(ex, "post-reconnect cache flush failed"); }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis unavailable - running without cache");
            _redis = null;
        }
    }

    IDatabase? Db => _redis?.GetDatabase();

    // Skip work while disconnected (fast degradation), but keep the multiplexer:
    // it reconnects by itself and IsConnected becomes true again.
    bool Available => _redis is { IsConnected: true };

    async Task<T?> GetAsync<T>(string key)
    {
        if (!Available) return default;
        try
        {
            var v = await Db!.StringGetAsync(key);
            return v.IsNull ? default : JsonSerializer.Deserialize<T>(v.ToString()!, Json);
        }
        catch (Exception ex) { _logger.LogDebug(ex, "cache read failed {Key}", key); return default; }
    }

    async Task SetAsync<T>(string key, T value, TimeSpan ttl)
    {
        if (!Available) return;
        try { await Db!.StringSetAsync(key, JsonSerializer.Serialize(value, Json), ttl); }
        catch (Exception ex) { _logger.LogDebug(ex, "cache write failed {Key}", key); }
    }

    async Task InvalidateAsync(string prefix)
    {
        try
        {
            if (_redis is null) return;
            foreach (var ep in _redis.GetEndPoints())
            {
                var server = _redis.GetServer(ep);
                if (!server.IsConnected) continue;
                foreach (var key in server.Keys(pattern: prefix + "*"))
                    await Db!.KeyDeleteAsync(key);
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "cache invalidation failed {Prefix}", prefix); }
    }

    // Versioned keys close the cache-aside race: a reader that started before an
    // invalidation writes only to the old version, which is never read again.
    // One namespace for everything this app caches, so nothing else is touched.
    const string KeyPrefix = "ledger:";
    static string VersionKey(string family) => $"{KeyPrefix}{family}:ver";

    async Task<string> VersionAsync(string family)
    {
        if (!Available) return "0";
        try { var v = await Db!.StringGetAsync(VersionKey(family)); return v.IsNull ? "0" : v.ToString(); }
        catch { return "0"; }
    }

    async Task BumpAsync(string family)
    {
        if (!Available) return;
        try { await Db!.StringIncrementAsync(VersionKey(family)); }
        catch (Exception ex) { _logger.LogDebug(ex, "cache version bump failed {Family}", family); }
    }

    public async Task<(string Version, List<BranchResponse>? Value)> GetBranchesAsync()
    {
        var version = await VersionAsync("branches");
        return (version, await GetAsync<List<BranchResponse>>($"{KeyPrefix}branches:all:{version}"));
    }

    public async Task SetBranchesAsync(string version, List<BranchResponse> value)
    {
        if (await VersionAsync("branches") != version) return;   // invalidated meanwhile
        await SetAsync($"{KeyPrefix}branches:all:{version}", value, TimeSpan.FromMinutes(30));
    }

    public async Task<(string Version, List<ProgramResponse>? Value)> GetProgramsAsync()
    {
        var version = await VersionAsync("programs");
        return (version, await GetAsync<List<ProgramResponse>>($"{KeyPrefix}programs:all:{version}"));
    }

    public async Task SetProgramsAsync(string version, List<ProgramResponse> value)
    {
        if (await VersionAsync("programs") != version) return;   // invalidated meanwhile
        await SetAsync($"{KeyPrefix}programs:all:{version}", value, TimeSpan.FromMinutes(30));
    }
    public async Task<bool> PingAsync()
    {
        if (!Available) return false;
        try { await Db!.PingAsync(); return true; }
        catch { return false; }
    }

    public async Task InvalidateSetupAsync()
    {
        await BumpAsync("branches");
        await BumpAsync("programs");
    }
}
