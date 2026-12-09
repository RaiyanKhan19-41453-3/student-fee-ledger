using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Ledger.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using static Ledger.Services.LedgerHelpers;

namespace Ledger.Services;

public interface IEnrollmentService
{
    Task<EnrollmentResponse> EnrollAsync(CreateEnrollmentRequest req);
    Task<(List<StudentSummaryResponse> Items, int Total)> GetStudentsAsync(string? search, int? page = null, int? pageSize = null);
    Task<(StudentDetailResponse Detail, int PaymentsTotal)> GetStudentAsync(string studentId, int? paymentsPage = null, int? paymentsPageSize = null);
}

public sealed class EnrollmentService(LedgerDbContext db, IHubContext<LedgerHub> hub, ILogger<EnrollmentService> logger) : IEnrollmentService
{
    public async Task<EnrollmentResponse> EnrollAsync(CreateEnrollmentRequest req)
    {
        if (req.DiscountPercent < 0 || req.DiscountPercent > 100) throw new ValidationException("discountPercent must be between 0 and 100.");
        if (req.DiscountPercent * 100 != decimal.Truncate(req.DiscountPercent * 100))
            throw new ValidationException("discountPercent may have at most 2 decimal places.");

        if (!await db.Branches.AnyAsync(b => b.Id == req.BranchId)) throw new NotFoundException("Branch not found.");

        var studentName = req.StudentName?.Trim() ?? "";
        var mobile = req.Mobile?.Trim() ?? "";
        if (studentName.Length == 0 || mobile.Length == 0)
            throw new ValidationException("Student name and mobile are required.");

        Enrollment e;
        for (var attempt = 0; ; attempt++)
        {
            var program = await db.Programs.Include(p => p.Courses).FirstOrDefaultAsync(p => p.Id == req.ProgramId)
                          ?? throw new NotFoundException("TrainingProgram not found.");

            var ids = req.CourseIds.Distinct().ToList();
            var chosen = program.Courses.Where(c => ids.Contains(c.Id)).ToList();
            if (chosen.Count != ids.Count) throw new ValidationException("One or more course IDs are invalid for this program.");

            // Mobile is the identity: reuse the same Students row for a returning student.
            var student = await db.Students.FirstOrDefaultAsync(s => s.Mobile == mobile);
            if (student is null)
            {
                student = new Student { Id = NewId("st_"), Name = studentName, Mobile = mobile };
                db.Students.Add(student);
            }

            var totalFee = chosen.Sum(c => (decimal)c.FeeAmount);
            var discount = RoundHalfUp(totalFee * req.DiscountPercent / 100m);
            e = new Enrollment
            {
                Id = NewId("en_"),
                StudentId = student.Id,
                Student = student,
                StudentName = studentName,
                Mobile = mobile,
                BranchId = req.BranchId,
                ProgramId = req.ProgramId,
                DiscountPercent = req.DiscountPercent,
                TotalFee = (long)totalFee,
                DiscountAmount = discount,
                TotalPayable = (long)totalFee - discount
            };
            foreach (var c in chosen)
                e.Courses.Add(new EnrollmentCourse
                {
                    Id = NewId("ec_"),
                    CourseId = c.Id,
                    CourseName = c.Name,
                    FeeAmount = c.FeeAmount
                });
            db.Enrollments.Add(e);
            await db.OutboxAsync("EnrollmentCreated", new { enrollmentId = e.Id, studentName, totalPayable = e.TotalPayable }, e.Id);

            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Another cashier admitted the same mobile at the same instant.
                // The whole save rolled back; retry with a fresh tracker and reuse
                // their Student row. Bounded: after 3 collisions report a conflict
                // instead of leaking a 500.
                if (attempt < 2)
                {
                    db.ChangeTracker.Clear();
                    continue;
                }
                if (IsUniqueViolationOn(ex, "Mobile"))
                    throw new ConflictException("DUPLICATE_STUDENT", "A student with this mobile was admitted at the same moment. Please retry.");
                throw;
            }
            break;
        }
        await LedgerLive.NotifyAsync(hub, e.BranchId, "EnrollmentCreated", logger);
        // The Branch navigation is not loaded on this path; fill the name explicitly
        // so the create response matches GET /students/{id} instead of returning "".
        var branchName = await db.Branches.AsNoTracking()
            .Where(b => b.Id == e.BranchId).Select(b => b.Name).FirstOrDefaultAsync() ?? "";
        return ToResponse(e, 0) with { BranchName = branchName };   // a brand-new enrollment has no payments
    }

    public async Task<(List<StudentSummaryResponse> Items, int Total)> GetStudentsAsync(
        string? search, int? page = null, int? pageSize = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var q = db.Enrollments.AsNoTracking().Include(e => e.TrainingProgram).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            // ILIKE with an explicit escape character, on the plain columns, so the
            // pg_trgm GIN indexes can serve the search. (The previous lower()+strpos
            // form was a sequential scan; a naive ILIKE without escaping would treat
            // a literal % or _ in the term as a wildcard - there is a regression
            // test for exactly that.)
            var term = search.Trim()
                .Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{term}%";
            q = q.Where(e => EF.Functions.ILike(e.StudentName, pattern, "\\")
                          || EF.Functions.ILike(e.Mobile, pattern, "\\"));
        }

        var total = await q.CountAsync();
        q = q.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id);
        if (page is not null && pageSize is not null)
            q = q.Skip((page.Value - 1) * pageSize.Value).Take(pageSize.Value);

        var rows = await q.ToListAsync();
        // Only aggregate payments for the students actually returned.
        var ids = rows.Select(e => e.Id).ToList();
        var paidMap = ids.Count == 0 ? new Dictionary<string, long>() : await db.Payments.AsNoTracking()
            .Where(p => ids.Contains(p.EnrollmentId) && !db.Reversals.Any(r => r.PaymentId == p.Id))
            .GroupBy(p => p.EnrollmentId)
            .Select(g => new { g.Key, Paid = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Paid);

        var items = rows.Select(e =>
        {
            var paid = paidMap.GetValueOrDefault(e.Id);
            return new StudentSummaryResponse(e.Id, e.StudentName, e.Mobile,
                e.TrainingProgram?.Name ?? "", e.TotalPayable, paid, e.TotalPayable - paid);
        }).ToList();
        await tx.CommitAsync();
        return (items, total);
    }

    public async Task<(StudentDetailResponse Detail, int PaymentsTotal)> GetStudentAsync(
        string studentId, int? paymentsPage = null, int? paymentsPageSize = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var e = await db.Enrollments.AsNoTracking().Include(x => x.Branch)
            .Include(x => x.TrainingProgram).Include(x => x.Courses)
            .FirstOrDefaultAsync(x => x.Id == studentId)
            ?? throw new NotFoundException("Student not found.");

        var paymentsQ = db.Payments.AsNoTracking().Where(p => p.EnrollmentId == studentId);
        var paymentsTotal = await paymentsQ.CountAsync();
        // Paid is over ALL payments, never just the current page.
        var paid = await paymentsQ
            .Where(p => !db.Reversals.Any(r => r.PaymentId == p.Id))
            .SumAsync(p => p.Amount);

        IQueryable<Payment> pageQ = paymentsQ.OrderByDescending(p => p.ReceivedAt).ThenBy(p => p.Id);   // newest first
        if (paymentsPage is not null && paymentsPageSize is not null)
            pageQ = pageQ.Skip((paymentsPage.Value - 1) * paymentsPageSize.Value).Take(paymentsPageSize.Value);
        var payments = await pageQ.ToListAsync();

        // Only the reversals of the payments on this page: the history is
        // unbounded, the response should not be.
        var pageIds = payments.Select(p => p.Id).ToList();
        var reversals = pageIds.Count == 0 ? new List<Reversal>() : await db.Reversals.AsNoTracking()
            .Where(r => pageIds.Contains(r.PaymentId))
            .OrderBy(r => r.ReversedAt).ToListAsync();
        var reversedIds = reversals.Select(r => r.PaymentId).ToHashSet();

        await tx.CommitAsync();
        return (new StudentDetailResponse(
            ToResponse(e, paid),
            payments.Select(p => new PaymentResponse(p.Id, p.EnrollmentId, p.BranchId, p.Amount,
                p.ReceivedAt, p.ReceiptNo, reversedIds.Contains(p.Id))).ToList(),
            reversals.Select(r => new ReversalResponse(r.Id, r.PaymentId, r.Reason, r.ReversedAt)).ToList()),
            paymentsTotal);
    }
}
