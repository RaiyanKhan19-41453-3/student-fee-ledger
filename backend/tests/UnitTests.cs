using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Ledger.Services;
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
        return new LedgerService(db, cache.Object, new Mock<ILogger<LedgerService>>().Object);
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
