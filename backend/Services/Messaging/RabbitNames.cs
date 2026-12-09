namespace Ledger.Services.Messaging;

public static class RabbitNames
{
    public const string Exchange = "ledger.events";
    public const string RetryExchange = "ledger.retry";
    public const string DeadExchange = "ledger.dlx";

    public const string NotificationQueue = "ledger.notifications";
    public const string RetryQueue = "ledger.notifications.retry";
    public const string DeadQueue = "ledger.notifications.dead";

    public const string RetryRoutingKey = "notification.retry";
    public const string DeadRoutingKey = "notification.dead";
    public const string Consumer = "notifications";
}
