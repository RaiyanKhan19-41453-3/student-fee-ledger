using System.Text.Json;
using Ledger.Dtos;
using StackExchange.Redis;

namespace Ledger.Services;

public interface ICacheService
{
    Task<List<BranchResponse>?> GetBranchesAsync();
    Task SetBranchesAsync(List<BranchResponse> value);
    Task<List<ProgramResponse>?> GetProgramsAsync();
    Task SetProgramsAsync(List<ProgramResponse> value);
    Task<CollectionResponse?> GetCollectionAsync(string branchId, string date);
    Task SetCollectionAsync(string branchId, string date, CollectionResponse value);
    Task InvalidateSetupAsync();
    Task InvalidateCollectionAsync(string branchId);
    Task InvalidateStudentAsync(string studentId);
    Task<bool> PingAsync();
}

/// <summary>
/// Redis is used for read-heavy, setup-like data (branches, programs) and daily collection reports.
/// Cache misses are transparent — correctness never depends on Redis being available.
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
            var url = config["Redis:ConnectionString"]
                      ?? Environment.GetEnvironmentVariable("REDIS_URL")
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
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis unavailable — running without cache");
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

    public Task<List<BranchResponse>?> GetBranchesAsync() => GetAsync<List<BranchResponse>>("branches:all");
    public Task SetBranchesAsync(List<BranchResponse> v) => SetAsync("branches:all", v, TimeSpan.FromMinutes(30));
    public Task<List<ProgramResponse>?> GetProgramsAsync() => GetAsync<List<ProgramResponse>>("programs:all");
    public Task SetProgramsAsync(List<ProgramResponse> v) => SetAsync("programs:all", v, TimeSpan.FromMinutes(30));
    public Task<CollectionResponse?> GetCollectionAsync(string b, string d) => GetAsync<CollectionResponse>($"collection:{b}:{d}");
    public Task SetCollectionAsync(string b, string d, CollectionResponse v) => SetAsync($"collection:{b}:{d}", v, TimeSpan.FromMinutes(5));
    public async Task<bool> PingAsync()
    {
        if (!Available) return false;
        try { await Db!.PingAsync(); return true; }
        catch { return false; }
    }

    public async Task InvalidateSetupAsync()
    {
        await InvalidateAsync("branches:");
        await InvalidateAsync("programs:");
    }
    public Task InvalidateCollectionAsync(string b) => InvalidateAsync($"collection:{b}:");
    public Task InvalidateStudentAsync(string id) => Task.CompletedTask; // student details are always read from DB
}
