using System.Diagnostics.Metrics;

namespace Ledger.Services;

/// <summary>Application metrics exported through OpenTelemetry.</summary>
public static class LedgerMetrics
{
    public const string MeterName = "Ledger";
    public const string SourceName = "Ledger";

    static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Payments = Meter.CreateCounter<long>("ledger.payments", unit: "{payment}");
    public static readonly Counter<long> Reversals = Meter.CreateCounter<long>("ledger.reversals", unit: "{reversal}");
    public static readonly Counter<long> Receipts = Meter.CreateCounter<long>("ledger.receipts", unit: "{receipt}");
    public static readonly Counter<long> EventsPublished = Meter.CreateCounter<long>("ledger.events.published", unit: "{event}");
    public static readonly Counter<long> EventsConsumed = Meter.CreateCounter<long>("ledger.events.consumed", unit: "{event}");
    public static readonly Counter<long> OutboxDeadLettered = Meter.CreateCounter<long>("ledger.outbox.deadlettered", unit: "{event}");
    public static readonly Counter<long> ReceiptIntegrityMismatches = Meter.CreateCounter<long>("ledger.receipt.integrity.mismatches", unit: "{branch}");
}
