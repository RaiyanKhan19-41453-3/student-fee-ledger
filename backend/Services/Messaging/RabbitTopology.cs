using System.Runtime.CompilerServices;
using RabbitMQ.Client;

namespace Ledger.Services.Messaging;

/// <summary>
/// Declares the durable exchanges, queues and bindings. Declaration is
/// idempotent and must also happen on any *new* connection (broker replaced,
/// volume wiped, connection recreated): <see cref="EnsureDeclaredAsync"/>
/// tracks which connection objects have been declared against and is called
/// by the topology service (periodically, as a reconciler), the outbox
/// publisher and the notification consumer before they use the broker.
/// Declarations are identical every time; a pre-existing entity with
/// different arguments surfaces as a precondition error, never silently.
/// </summary>
public sealed class RabbitTopology(RabbitConnection rabbit, ILogger<RabbitTopology> logger) : BackgroundService
{
    static readonly ConditionalWeakTable<IConnection, object> DeclaredOn = new();
    static readonly SemaphoreSlim DeclareGate = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!rabbit.Enabled)
        {
            logger.LogInformation("RabbitMQ not configured; messaging is disabled");
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            var conn = await rabbit.GetAsync(ct);
            if (conn is null)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(3), ct); } catch (OperationCanceledException) { return; }
                continue;
            }
            try
            {
                await EnsureDeclaredAsync(conn, ct);
                logger.LogInformation("RabbitMQ topology ready");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not declare RabbitMQ topology; retrying");
            }
            // Periodic reconciliation: declarations are idempotent, and this
            // also heals a broker that was replaced/reset since startup.
            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Declares the full topology on this connection unless already done for it.</summary>
    public static async Task EnsureDeclaredAsync(IConnection conn, CancellationToken ct = default)
    {
        await DeclareGate.WaitAsync(ct);
        try
        {
            lock (DeclaredOn)
            {
                if (DeclaredOn.TryGetValue(conn, out _)) return;
            }
            await using var ch = await conn.CreateChannelAsync(cancellationToken: ct);
            await DeclareOnAsync(ch, ct);
            lock (DeclaredOn)
            {
                DeclaredOn.Remove(conn);
                DeclaredOn.Add(conn, new object());
            }
        }
        finally
        {
            DeclareGate.Release();
        }
    }

    static async Task DeclareOnAsync(IChannel ch, CancellationToken ct)
    {
        await ch.ExchangeDeclareAsync(RabbitNames.Exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: ct);
        await ch.ExchangeDeclareAsync(RabbitNames.RetryExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: ct);
        await ch.ExchangeDeclareAsync(RabbitNames.DeadExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: ct);

        await ch.QueueDeclareAsync(RabbitNames.NotificationQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = RabbitNames.DeadExchange,
                ["x-dead-letter-routing-key"] = RabbitNames.DeadRoutingKey,
            }, cancellationToken: ct);
        await ch.QueueBindAsync(RabbitNames.NotificationQueue, RabbitNames.Exchange, "#", cancellationToken: ct);

        await ch.QueueDeclareAsync(RabbitNames.RetryQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = RabbitNames.Exchange,
                ["x-dead-letter-routing-key"] = "notification",
            }, cancellationToken: ct);
        await ch.QueueBindAsync(RabbitNames.RetryQueue, RabbitNames.RetryExchange, RabbitNames.RetryRoutingKey, cancellationToken: ct);

        await ch.QueueDeclareAsync(RabbitNames.DeadQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);
        await ch.QueueBindAsync(RabbitNames.DeadQueue, RabbitNames.DeadExchange, RabbitNames.DeadRoutingKey, cancellationToken: ct);
    }
}
