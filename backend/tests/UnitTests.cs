using System.Diagnostics.Metrics;
using Ledger.Data;
using Ledger.Dtos;
using Ledger.Hubs;
using Ledger.Models;
using Ledger.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Ledger.Tests;

public class ConnectionStringUnitTests
{
    [Fact]
    public void KeyValueConnectionStringPassesThroughUnchanged()
    {
        const string kv = "Host=db;Port=5432;Database=ledger;Username=postgres;Password=secret";
        Assert.Equal(kv, Ledger.Data.ConnectionStringResolver.Normalize(kv));
    }

    [Theory]
    [InlineData("postgres://user:pass@localhost:5433/mydb")]
    [InlineData("postgresql://user:pass@localhost:5433/mydb")]
    public void PostgresUriIsConvertedForNpgsql(string url)
    {
        var parsed = new Npgsql.NpgsqlConnectionStringBuilder(
            Ledger.Data.ConnectionStringResolver.Normalize(url));
        Assert.Equal("localhost", parsed.Host);
        Assert.Equal(5433, parsed.Port);
        Assert.Equal("mydb", parsed.Database);
        Assert.Equal("user", parsed.Username);
        Assert.Equal("pass", parsed.Password);
    }

    [Fact]
    public void PostgresUriPreservesUrlEncodedPoolSize()
    {
        var parsed = new Npgsql.NpgsqlConnectionStringBuilder(
            Ledger.Data.ConnectionStringResolver.Normalize(
                "postgres://u:p@db:5432/ledger?Maximum%20Pool%20Size=20"));
        Assert.Equal(20, parsed.MaxPoolSize);
    }

    [Fact]
    public void PostgresUriPreservesSslModeAndEncodedPassword()
    {
        var parsed = new Npgsql.NpgsqlConnectionStringBuilder(
            Ledger.Data.ConnectionStringResolver.Normalize("postgres://u:p%40ss@db.example.com:5432/app?sslmode=require"));
        Assert.Equal("db.example.com", parsed.Host);
        Assert.Equal("p@ss", parsed.Password);
        Assert.Equal(Npgsql.SslMode.Require, parsed.SslMode);
    }
}

/// <summary>
/// Pure unit tests: no server, no PostgreSQL. ICacheService and ILogger are mocked,
/// and an in-memory DbContext isolates the domain logic - the "unit testing with
/// mocking" practice called out in the job description.
/// </summary>
public class MoneyUnitTests
{
    static LedgerService Service(out LedgerDbContext db, out Mock<ICacheService> cache)
    {
        var options = new DbContextOptionsBuilder<LedgerDbContext>()
            .UseInMemoryDatabase("unit-" + Guid.NewGuid().ToString("N")).Options;
        db = new LedgerDbContext(options);
        db.Branches.Add(new Branch { Id = "b1", Code = "01", Name = "Dhaka" });
        var program = new TrainingProgram { Id = "pr1", Name = "Web" };
        program.Courses.Add(new Course { Id = "co1", Name = "Frontend", FeeAmount = 1000 });
        program.Courses.Add(new Course { Id = "co2", Name = "Backend", FeeAmount = 2000 });
        db.Programs.Add(program);
        db.SaveChanges();
        db.ChangeTracker.Clear();

        cache = new Mock<ICacheService>();
        var hub = new Mock<IHubContext<LedgerHub>>();
        return new LedgerService(
            new SetupService(db, cache.Object),
            new EnrollmentService(db, hub.Object, new Mock<ILogger<EnrollmentService>>().Object),
            new PaymentService(db, hub.Object, new Mock<ILogger<PaymentService>>().Object),
            new ReportService(db));
    }

    [Theory]
    [InlineData(0, 3000, 0)]
    [InlineData(15, 3000, 450)]
    [InlineData(8.75, 1000, 88)]   // 87.5 rounds UP, not to even
    public async Task EnrollmentUsesHalfUpWholeTakaDiscountAndSnapshotsFees(
        decimal discount, decimal fee, long expectedDiscount)
    {
        var svc = Service(out var db, out _);
        var courseCount = fee == 1000 ? 1 : 2;
        var ids = courseCount == 1 ? new[] { "co1" } : new[] { "co1", "co2" };

        var result = await svc.EnrollAsync(new CreateEnrollmentRequest(
            "Test Student", "01712345678", "b1", "pr1", ids.ToList(), discount));

        Assert.Equal(expectedDiscount, result.DiscountAmount);
        Assert.Equal((long)fee - expectedDiscount, result.TotalPayable);
        Assert.Equal((long)fee, result.Courses.Sum(c => c.FeeAmount));
        Assert.Equal(courseCount, result.Courses.Count);
        Assert.Equal("Dhaka", result.BranchName);   // create response must not blank the branch
        db.Dispose();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100.01)]
    [InlineData(8.123)]
    public async Task InvalidDiscountIsRejectedBeforeAnyWrite(decimal discount)
    {
        var svc = Service(out var db, out _);
        await Assert.ThrowsAsync<ValidationException>(() => svc.EnrollAsync(
            new CreateEnrollmentRequest("Test Student", "01712345678", "b1", "pr1", ["co1"], discount)));
        Assert.Empty(db.Enrollments);
        db.Dispose();
    }
}

/// <summary>
/// Notification dispatch: a successful send marks the row Sent; a failing
/// provider increments attempts per row, stays Queued, and turns Failed only
/// after 5 attempts - one bad message never blocks the batch.
/// </summary>
public class NotificationDispatchUnitTests
{
    static (MaintenanceJobs Jobs, LedgerDbContext Db, Notification N) Setup(Mock<INotificationSender> sender)
    {
        var db = new LedgerDbContext(new DbContextOptionsBuilder<LedgerDbContext>()
            .UseInMemoryDatabase("notify-" + Guid.NewGuid().ToString("N")).Options);
        var n = new Notification { Id = "nt1", EventId = "ev1", Mobile = "01712345678", Message = "Paid" };
        db.Notifications.Add(n);
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var jobs = new MaintenanceJobs(db, sender.Object, new Mock<ILogger<MaintenanceJobs>>().Object);
        return (jobs, db, n);
    }

    [Fact]
    public async Task SuccessfulSendMarksNotificationSent()
    {
        var sender = new Mock<INotificationSender>();
        sender.Setup(s => s.SendAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var (jobs, db, _) = Setup(sender);

        await jobs.DispatchNotifications();

        var n = await db.Notifications.SingleAsync();
        Assert.Equal("Sent", n.Status);
        Assert.NotNull(n.SentAt);
        Assert.Equal(0, n.Attempts);
        db.Dispose();
    }

    [Fact]
    public async Task FailingSendRetriesThenMarksFailedAfterFiveAttempts()
    {
        var sender = new Mock<INotificationSender>();
        sender.Setup(s => s.SendAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("provider down"));
        var (jobs, db, _) = Setup(sender);

        await jobs.DispatchNotifications();
        var n = await db.Notifications.SingleAsync();
        Assert.Equal("Queued", n.Status);
        Assert.Equal(1, n.Attempts);
        Assert.Contains("provider down", n.LastError);

        for (var i = 0; i < 4; i++) await jobs.DispatchNotifications();
        n = await db.Notifications.SingleAsync();
        Assert.Equal("Failed", n.Status);
        Assert.Equal(5, n.Attempts);
        db.Dispose();
    }

    [Fact]
    public async Task ReceiptIntegrityMismatch_IncrementsMetric()
    {
        long total = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "ledger.receipt.integrity.mismatches")
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => total += value);
        listener.Start();

        var db = new LedgerDbContext(new DbContextOptionsBuilder<LedgerDbContext>()
            .UseInMemoryDatabase("integrity-" + Guid.NewGuid().ToString("N")).Options);
        // Counter says 3 receipts, there are 0 payment rows: a mismatch.
        db.Branches.Add(new Branch { Id = "b1", Code = "01", Name = "Dhaka" });
        db.Counters.Add(new BranchReceiptCounter { BranchId = "b1", LastNumber = 3 });
        await db.SaveChangesAsync();

        var jobs = new MaintenanceJobs(db, new Mock<INotificationSender>().Object,
            new Mock<ILogger<MaintenanceJobs>>().Object);
        await jobs.CheckReceiptIntegrity();

        Assert.Equal(1, total);
        db.Dispose();
    }
}
