using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Ledger.Services;

/// <summary>Shared ledger helpers: ids, Dhaka day math, rounding, snapshot mapping, outbox appends.</summary>
public static class LedgerHelpers
{
    public static string NewId(string p) => p + Guid.NewGuid().ToString("N");

    // Bangladesh is permanently UTC+6 (no DST) - fixed offset, no tzdata dependency.
    static readonly TimeSpan DhakaOffset = TimeSpan.FromHours(6);
    public static (DateTime Start, DateTime End) DhakaDayRangeUtc(string yyyyMmDd)
    {
        var d = DateOnly.ParseExact(yyyyMmDd, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        static DateTime DayStart(DateOnly day)
        {
            var midnight = new DateTime(day.Year, day.Month, day.Day, 0, 0, 0, DateTimeKind.Utc);
            // Check BEFORE subtracting: 0001-01-01 00:00 minus 6h would overflow.
            return midnight < DateTime.MinValue + DhakaOffset ? DateTime.MinValue : midnight - DhakaOffset;
        }

        return (DayStart(d), d == DateOnly.MaxValue ? DateTime.MaxValue : DayStart(d.AddDays(1)));
    }
    public static long RoundHalfUp(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);

    // A concurrent duplicate slips past the AnyAsync pre-check; the unique index
    // is the real guard, so translate its 23505 into the same 409.
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: "23505" };

    public static bool IsUniqueViolationOn(DbUpdateException ex, string constraintPart) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: "23505" } pg
        && (pg.ConstraintName?.Contains(constraintPart, StringComparison.OrdinalIgnoreCase) ?? false);

    public static EnrollmentResponse ToResponse(Enrollment e, long paid)
    {
        // `paid` is required on purpose: summing e.Payments here would silently
        // count reversed payments, since reversal state lives in the Reversal table.

        return new EnrollmentResponse(
            e.Id, e.StudentName, e.Mobile, e.BranchId, e.Branch?.Name ?? "",
            e.ProgramId, e.TrainingProgram?.Name ?? "", e.DiscountPercent,
            e.TotalFee, e.DiscountAmount, e.TotalPayable, paid,
            e.TotalPayable - paid, e.CreatedAt,
            // Deterministic order: EF collection order is unspecified, so sort explicitly.
            e.Courses.OrderBy(c => c.CourseName, StringComparer.Ordinal).ThenBy(c => c.CourseId, StringComparer.Ordinal)
                .Select(c => new EnrollmentCourseResponse(c.CourseId, c.CourseName, c.FeeAmount)).ToList());
    }

    public static Task OutboxAsync(this LedgerDbContext db, string type, object payload, string? correlationId = null)
    {
        db.Outbox.Add(new OutboxEvent
        {
            Id = NewId("o_"),
            Type = type,
            CorrelationId = correlationId,
            Payload = System.Text.Json.JsonSerializer.Serialize(payload)
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// Applies optional paging without int32 overflow: (page-1)*pageSize is computed
    /// in long, and a skip beyond int.MaxValue is simply an empty page (the caller
    /// still reports the real total). Without this, page=99999999 overflows to a
    /// negative Skip and a 500.
    /// </summary>
    public static IQueryable<T> Paged<T>(IQueryable<T> query, int? page, int? pageSize)
    {
        if (page is null || pageSize is null) return query;
        var skip = (long)(page.Value - 1) * pageSize.Value;
        return skip > int.MaxValue ? query.Take(0) : query.Skip((int)skip).Take(pageSize.Value);
    }

    /// <summary>Quoted physical table name from EF metadata, so raw SQL cannot drift from the model on a rename.</summary>
    public static string QuotedTable<T>(LedgerDbContext db) where T : class
        => "\"" + db.Model.FindEntityType(typeof(T))!.GetTableName()! + "\"";
}
