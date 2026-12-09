using RabbitMQ.Client;

namespace Ledger.Services.Messaging;

/// <summary>Declares the durable exchanges, queues and bindings once at startup.</summary>
public sealed class RabbitTopology(RabbitConnection rabbit, ILogger<RabbitTopology> logger) : BackgroundService
{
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
                await using var ch = await conn.CreateChannelAsync(cancellationToken: ct);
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

                logger.LogInformation("RabbitMQ topology ready");
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not declare RabbitMQ topology; retrying");
                try { await Task.Delay(TimeSpan.FromSeconds(3), ct); } catch (OperationCanceledException) { return; }
            }
        }
    }
}
