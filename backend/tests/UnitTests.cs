using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Ledger.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Ledger.Tests;

/// <summary>
/// Pure unit tests: no server, no PostgreSQL. ICacheService and ILogger are mocked,
/// and an in-memory DbContext isolates the domain logic — the "unit testing with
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
        var svc = Service(out var db, out var cache);
        var courseCount = fee == 1000 ? 1 : 2;
        var ids = courseCount == 1 ? new[] { "co1" } : new[] { "co1", "co2" };

        var result = await svc.EnrollAsync(new CreateEnrollmentRequest(
            "Test Student", "01712345678", "b1", "pr1", ids.ToList(), discount));

        Assert.Equal(expectedDiscount, result.DiscountAmount);
        Assert.Equal((long)fee - expectedDiscount, result.TotalPayable);
        Assert.Equal((long)fee, result.Courses.Sum(c => c.FeeAmount));
        Assert.Equal(courseCount, result.Courses.Count);
        cache.Verify(x => x.InvalidateStudentAsync(result.Id), Times.Once);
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
