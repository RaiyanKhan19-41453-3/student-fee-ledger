using RabbitMQ.Client;

namespace Ledger.Services.Messaging;

/// <summary>
/// One shared, self-healing RabbitMQ connection. If the broker is down the
/// caller gets null and the outbox keeps the events safe in PostgreSQL.
/// </summary>
public sealed class RabbitConnection(IConfiguration config, ILogger<RabbitConnection> logger) : IAsyncDisposable
{
    readonly SemaphoreSlim _lock = new(1, 1);
    IConnection? _connection;

    public string? Uri { get; } =
        config["RabbitMQ:Uri"] ?? Environment.GetEnvironmentVariable("RABBITMQ_URL");

    public bool Enabled => !string.IsNullOrWhiteSpace(Uri);

    public async Task<IConnection?> GetAsync(CancellationToken ct)
    {
        if (!Enabled) return null;
        if (_connection is { IsOpen: true }) return _connection;

        await _lock.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true }) return _connection;
            if (_connection is not null)
            {
                try { await _connection.DisposeAsync(); } catch { /* already broken */ }
                _connection = null;
            }
            var factory = new ConnectionFactory
            {
                Uri = new Uri(Uri!),
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
                ConsumerDispatchConcurrency = 1,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(2),
            };
            _connection = await factory.CreateConnectionAsync("fee-ledger", ct);
            logger.LogInformation("RabbitMQ connected");
            return _connection;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RabbitMQ unavailable; outbox events stay pending");
            return null;
        }
        finally { _lock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
        _lock.Dispose();
    }
}
