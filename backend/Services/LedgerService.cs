using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

public interface ILedgerService
{
    Task<BranchResponse> CreateBranchAsync(CreateBranchRequest req);
    Task<List<BranchResponse>> GetBranchesAsync();
    Task<ProgramResponse> CreateProgramAsync(CreateProgramRequest req);
    Task<(List<ProgramResponse> Items, int Total)> GetProgramsAsync(int? page = null, int? pageSize = null);
    Task<ProgramResponse?> UpdateCourseFeeAsync(string courseId, UpdateCourseFeeRequest req);
    Task<EnrollmentResponse> EnrollAsync(CreateEnrollmentRequest req);
    Task<(List<StudentSummaryResponse> Items, int Total)> GetStudentsAsync(string? search, int? page = null, int? pageSize = null);
    Task<(StudentDetailResponse Detail, int PaymentsTotal)> GetStudentAsync(string studentId, int? paymentsPage = null, int? paymentsPageSize = null);
    Task<PaymentResult> PayAsync(string studentId, string branchId, CreatePaymentRequest req, string? idempotencyKey = null);
    Task<ReversalResponse> ReverseAsync(string paymentId, CreateReversalRequest req);
    Task<CollectionResponse> GetCollectionAsync(string branchId, string date, int? paymentsPage = null, int? paymentsPageSize = null, int? reversalsPage = null, int? reversalsPageSize = null);
    Task<BranchDueResponse> GetBranchDueAsync(string branchId);
    Task<ReceiptResponse> GetReceiptAsync(string receiptNo);
}

/// <summary>Replayed=true means an Idempotency-Key matched an existing payment (HTTP 200 instead of 201).</summary>
public record PaymentResult(PaymentResponse Payment, bool Replayed);

public sealed class LedgerService(LedgerDbContext db, ICacheService cache, ILogger<LedgerService> logger)
    : ILedgerService
{
    static string NewId(string p) => p + Guid.NewGuid().ToString("N");

    // Bangladesh is permanently UTC+6 (no DST) - fixed offset, no tzdata dependency.
    static readonly TimeSpan DhakaOffset = TimeSpan.FromHours(6);
    static (DateTime Start, DateTime End) DhakaDayRangeUtc(string yyyyMmDd)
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
    static long RoundHalfUp(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);

    // A concurrent duplicate slips past the AnyAsync pre-check; the unique index
    // is the real guard, so translate its 23505 into the same 409.
    static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: "23505" };

    static bool IsUniqueViolationOn(DbUpdateException ex, string constraintPart) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: "23505" } pg
        && (pg.ConstraintName?.Contains(constraintPart, StringComparison.OrdinalIgnoreCase) ?? false);

    static EnrollmentResponse ToResponse(Enrollment e, long paid)
    {
        // `paid` is required on purpose: summing e.Payments here would silently
        // count reversed payments, since reversal state lives in the Reversal table.

        return new EnrollmentResponse(
            e.Id, e.StudentName, e.Mobile, e.BranchId, e.Branch?.Name ?? "",
            e.ProgramId, e.TrainingProgram?.Name ?? "", e.DiscountPercent,
            e.TotalFee, e.DiscountAmount, e.TotalPayable, paid,
            e.TotalPayable - paid, e.CreatedAt,
            e.Courses.Select(c => new EnrollmentCourseResponse(c.CourseId, c.CourseName, c.FeeAmount)).ToList());
    }

    async Task OutboxAsync(string type, object payload, string? correlationId = null)
    {
        db.Outbox.Add(new OutboxEvent
        {
            Id = NewId("o_"), Type = type, CorrelationId = correlationId,
            Payload = System.Text.Json.JsonSerializer.Serialize(payload)
        });
        await Task.CompletedTask;
    }

    // ── setup ────────────────────────────────────────────────────────────────
    public async Task<BranchResponse> CreateBranchAsync(CreateBranchRequest req)
    {
        // ASCII digits only: char.IsDigit also accepts Bengali/Arabic-Indic digits,
        // which would break the "10 numeric digits" receipt rule.
        if (req.Code.Length != 2 || !req.Code.All(ch => ch is >= '0' and <= '9'))
            throw new ValidationException("Branch code must be exactly 2 ASCII digits.");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException("Branch name is required.");
        if (await db.Branches.AnyAsync(b => b.Code == req.Code))
            throw new ConflictException("DUPLICATE_CODE", "A branch with this code already exists.");
        var b = new Branch { Id = NewId("b_"), Code = req.Code, Name = req.Name.Trim() };
        db.Branches.Add(b);
        db.Counters.Add(new BranchReceiptCounter { BranchId = b.Id, LastNumber = 0 });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        { throw new ConflictException("DUPLICATE_CODE", "A branch with this code already exists."); }
        await cache.InvalidateSetupAsync();
        return new BranchResponse(b.Id, b.Code, b.Name);
    }

    public async Task<List<BranchResponse>> GetBranchesAsync()
    {
        var (version, cached) = await cache.GetBranchesAsync();
        if (cached is not null) return cached;
        var list = await db.Branches.AsNoTracking().OrderBy(b => b.Code)
            .Select(b => new BranchResponse(b.Id, b.Code, b.Name)).ToListAsync();
        await cache.SetBranchesAsync(version, list);
        return list;
    }

    public async Task<ProgramResponse> CreateProgramAsync(CreateProgramRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException("Program name is required.");
        if (await db.Programs.AnyAsync(p => p.Name == req.Name.Trim()))
            throw new ConflictException("DUPLICATE_PROGRAM", "A program with this name already exists.");
        // JSON can carry null list elements even though the type is non-nullable.
        if (req.Courses is null || req.Courses.Count == 0 || req.Courses.Any(c => c is null || string.IsNullOrWhiteSpace(c.Name)))
            throw new ValidationException("Each course must have a name and a fee.");
        var courseNames = req.Courses.Select(c => c.Name.Trim()).ToList();
        if (courseNames.Count != courseNames.Distinct(StringComparer.OrdinalIgnoreCase).Count())
            throw new ValidationException("Course names must be unique within a program.");
        var p = new TrainingProgram { Id = NewId("pr_"), Name = req.Name.Trim() };
        foreach (var c in req.Courses)
            p.Courses.Add(new Course { Id = NewId("co_"), Name = c.Name.Trim(), FeeAmount = c.FeeAmount });
        db.Programs.Add(p);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        { throw new ConflictException("DUPLICATE_PROGRAM", "A program with this name already exists."); }
        await cache.InvalidateSetupAsync();
        return new ProgramResponse(p.Id, p.Name,
            p.Courses.Select(c => new CourseResponse(c.Id, c.Name, c.FeeAmount, c.UpdatedAt)).ToList());
    }

    public async Task<(List<ProgramResponse> Items, int Total)> GetProgramsAsync(int? page = null, int? pageSize = null)
    {
        static IQueryable<ProgramResponse> Project(IQueryable<TrainingProgram> q) =>
            q.Select(p => new ProgramResponse(p.Id, p.Name, p.Courses
                .OrderBy(c => c.Name)
                .Select(c => new CourseResponse(c.Id, c.Name, c.FeeAmount, c.UpdatedAt)).ToList()));

        // The unpaged list is cached (dropdowns need it); paged reads hit the DB.
        if (page is null || pageSize is null)
        {
            var (version, cached) = await cache.GetProgramsAsync();
            if (cached is not null) return (cached, cached.Count);
            var all = await Project(db.Programs.AsNoTracking().OrderBy(p => p.Name)).ToListAsync();
            await cache.SetProgramsAsync(version, all);
            return (all, all.Count);
        }

        var total = await db.Programs.CountAsync();
        var items = await Project(db.Programs.AsNoTracking().OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip((page.Value - 1) * pageSize.Value).Take(pageSize.Value)).ToListAsync();
        return (items, total);
    }

    public async Task<ProgramResponse?> UpdateCourseFeeAsync(string courseId, UpdateCourseFeeRequest req)
    {
        var c = await db.Courses.FirstOrDefaultAsync(x => x.Id == courseId);
        if (c is null) return null;
        c.FeeAmount = req.FeeAmount;                 // only current fee changes
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await cache.InvalidateSetupAsync();
        return await db.Programs.AsNoTracking().Include(p => p.Courses)
            .Where(p => p.Id == c.ProgramId)
            .Select(p => new ProgramResponse(p.Id, p.Name, p.Courses
                .Select(x => new CourseResponse(x.Id, x.Name, x.FeeAmount, x.UpdatedAt)).ToList()))
            .FirstAsync();
    }

    // ── enrollment ───────────────────────────────────────────────────────────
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
                Id = NewId("en_"), StudentId = student.Id, Student = student,
                StudentName = studentName, Mobile = mobile,
                BranchId = req.BranchId, ProgramId = req.ProgramId,
                DiscountPercent = req.DiscountPercent,
                TotalFee = (long)totalFee, DiscountAmount = discount,
                TotalPayable = (long)totalFee - discount
            };
            foreach (var c in chosen)
                e.Courses.Add(new EnrollmentCourse
                {
                    Id = NewId("ec_"), CourseId = c.Id, CourseName = c.Name, FeeAmount = c.FeeAmount
                });
            db.Enrollments.Add(e);
            await OutboxAsync("EnrollmentCreated", new { enrollmentId = e.Id, studentName, totalPayable = e.TotalPayable }, e.Id);

            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex) && attempt == 0)
            {
                // Another cashier admitted the same mobile at the same instant.
                // The whole save rolled back; retry once and reuse their Student row.
                db.ChangeTracker.Clear();
                continue;
            }
            break;
        }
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
            // lower + strpos, not ILIKE: EF renders ILIKE with ESCAPE '', so a
            // literal % or _ in a name/number could never be searched.
            var term = search.Trim().ToLowerInvariant();
            q = q.Where(e => e.StudentName.ToLower().Contains(term)
                          || e.Mobile.ToLower().Contains(term));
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

    // ── payment: the critical path ───────────────────────────────────────────
    public async Task<PaymentResult> PayAsync(string studentId, string branchId,
        CreatePaymentRequest req, string? idempotencyKey = null)
    {
        idempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (idempotencyKey is { Length: > 100 })
            throw new ValidationException("Idempotency-Key must be at most 100 characters.");

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 1. Serialise ALL operations on this student across processes (incl. reversal).
            var locked = await db.Enrollments.FromSqlInterpolated(
                $"SELECT * FROM \"Enrollments\" WHERE \"Id\" = {studentId} FOR UPDATE").FirstOrDefaultAsync();
            if (locked is null) { await tx.RollbackAsync(); throw new NotFoundException("Student not found."); }

            // The brief does not fix how a payment's branch is conveyed. The UI always
            // sends its selected branch (header or body); when a caller sends neither,
            // fall back to the enrollment branch instead of failing the payment.
            branchId = string.IsNullOrWhiteSpace(branchId) ? locked.BranchId : branchId.Trim();

            // A retried request with the same key returns the original payment.
            if (idempotencyKey is not null)
            {
                var replay = await ReplayAsync(idempotencyKey, studentId);
                if (replay is not null) { await tx.RollbackAsync(); return replay; }
            }

            if (!await db.Branches.AnyAsync(b => b.Id == branchId))
            { await tx.RollbackAsync(); throw new NotFoundException("Branch not found."); }

            if (req.ReceivedAt.HasValue && req.ReceivedAt.Value.Kind == DateTimeKind.Unspecified)
            { await tx.RollbackAsync(); throw new ValidationException("receivedAt must include a timezone (send UTC ISO 8601)."); }
            var receivedAt = req.ReceivedAt?.ToUniversalTime() ?? DateTime.UtcNow;
            if (receivedAt > DateTime.UtcNow)
            { await tx.RollbackAsync(); throw new ValidationException("receivedAt cannot be in the future."); }
            // Any past time is accepted: the brief lets the cashier enter when the
            // money was actually taken, which can precede admission data entry or
            // be typed at minute precision. Only the future is forbidden.

            // A payment counts toward due only if no Reversal row exists for it.
            var paid = await db.Payments
                .Where(p => p.EnrollmentId == studentId && !db.Reversals.Any(r => r.PaymentId == p.Id))
                .SumAsync(p => p.Amount);
            var due = locked.TotalPayable - paid;
            if (req.Amount > due)
            { await tx.RollbackAsync(); throw new OverpaymentException("Amount exceeds the student's due."); }

            // 2. Lock the per-branch counter; increment and payment are in ONE transaction.
            var counter = await db.Counters.FromSqlInterpolated(
                $"SELECT * FROM \"Counters\" WHERE \"BranchId\" = {branchId} FOR UPDATE").FirstOrDefaultAsync();
            if (counter is null) { await tx.RollbackAsync(); throw new NotFoundException("Branch counter not found."); }
            // 2-digit branch code + 8-digit sequence = exactly 10 digits. Refuse
            // rather than silently issue an 11-digit receipt at 100 million.
            if (counter.LastNumber >= 99_999_999)
            { await tx.RollbackAsync(); throw new ConflictException("RECEIPT_EXHAUSTED", "Receipt sequence for this branch is exhausted."); }
            counter.LastNumber += 1;
            var branch = await db.Branches.FirstAsync(b => b.Id == branchId);

            var payment = new Payment
            {
                Id = NewId("pa_"), EnrollmentId = studentId, BranchId = branchId,
                Amount = req.Amount, ReceivedAt = receivedAt, IdempotencyKey = idempotencyKey,
                ReceiptNo = branch.Code + counter.LastNumber.ToString("D8")
            };
            db.Payments.Add(payment);
            await OutboxAsync("PaymentReceived",
                new { paymentId = payment.Id, studentId, branchId, amount = payment.Amount, receiptNo = payment.ReceiptNo },
                payment.Id);

            try
            {
                await db.SaveChangesAsync();   // counter + payment + outbox - all or nothing
            }
            catch (DbUpdateException ex) when (idempotencyKey is not null && IsUniqueViolationOn(ex, "IdempotencyKey"))
            {
                // Same key raced on a different student: discard our allocation and
                // return the payment that won. The counter increment rolled back too.
                await tx.RollbackAsync();
                db.ChangeTracker.Clear();
                var replay = await ReplayAsync(idempotencyKey, studentId);
                if (replay is null) throw;
                return replay;
            }
            await tx.CommitAsync();

            LedgerMetrics.Payments.Add(1);
            LedgerMetrics.Receipts.Add(1);
            logger.LogInformation("Payment {Receipt} {Amount} for {Student}", payment.ReceiptNo, payment.Amount, studentId);

            return new PaymentResult(new PaymentResponse(payment.Id, studentId, branchId, payment.Amount,
                payment.ReceivedAt, payment.ReceiptNo, false), false);
        }
        catch (Exception)
        {
            try { await tx.RollbackAsync(); } catch { }
            throw;
        }
    }

    async Task<PaymentResult?> ReplayAsync(string key, string studentId)
    {
        var existing = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.IdempotencyKey == key);
        if (existing is null) return null;
        if (existing.EnrollmentId != studentId)
            throw new ConflictException("IDEMPOTENCY_KEY_REUSED", "This Idempotency-Key was already used for another student.");
        var reversed = await db.Reversals.AsNoTracking().AnyAsync(r => r.PaymentId == existing.Id);
        return new PaymentResult(new PaymentResponse(existing.Id, existing.EnrollmentId, existing.BranchId,
            existing.Amount, existing.ReceivedAt, existing.ReceiptNo, reversed), true);
    }

    // ── receipt reprint (bonus, read-only) ───────────────────────────────────
    public async Task<ReceiptResponse> GetReceiptAsync(string receiptNo)
    {
        var p = await db.Payments.AsNoTracking()
            .Include(x => x.Branch)
            .Include(x => x.Enrollment)
            .Include(x => x.Enrollment).ThenInclude(e => e.TrainingProgram)
            .FirstOrDefaultAsync(x => x.ReceiptNo == receiptNo)
            ?? throw new NotFoundException("Receipt not found.");
        var rev = await db.Reversals.AsNoTracking().FirstOrDefaultAsync(r => r.PaymentId == p.Id);
        return new ReceiptResponse(p.Id, p.EnrollmentId, p.ReceiptNo,
            p.Enrollment.StudentName, p.Enrollment.Mobile, p.Enrollment.TrainingProgram.Name,
            p.Branch.Name, p.Branch.Code, p.Amount, p.ReceivedAt,
            rev is not null, rev?.Reason, rev?.ReversedAt);
    }

    // ── reversal: immutable ledger ───────────────────────────────────────────
    public async Task<ReversalResponse> ReverseAsync(string paymentId, CreateReversalRequest req)
    {
        // The DTO checks the raw length; "  a  " must not slip through as 5 chars.
        var reason = req.Reason.Trim();
        if (reason.Length < 2) throw new ValidationException("Reversal reason is required.");

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId)
                          ?? throw new NotFoundException("Payment not found.");
            // Serialise with payments on the same student.
            await db.Enrollments.FromSqlInterpolated(
                $"SELECT * FROM \"Enrollments\" WHERE \"Id\" = {payment.EnrollmentId} FOR UPDATE").FirstAsync();

            if (await db.Reversals.AnyAsync(r => r.PaymentId == paymentId))
            { await tx.RollbackAsync(); throw new ConflictException("ALREADY_REVERSED", "This payment was already reversed."); }

            var r = new Reversal
            {
                Id = NewId("rv_"), PaymentId = paymentId,
                Reason = reason, ReversedAt = DateTime.UtcNow
            };
            db.Reversals.Add(r);
            // The Payment row is NEVER touched - not even a flag. Its reversal
            // status is derived from this Reversal row everywhere it is read.
            await OutboxAsync("PaymentReversed",
                new { reversalId = r.Id, paymentId, studentId = payment.EnrollmentId, branchId = payment.BranchId,
                      amount = payment.Amount, receiptNo = payment.ReceiptNo, reversedAt = r.ReversedAt }, r.Id);

            await db.SaveChangesAsync();
            await tx.CommitAsync();

            LedgerMetrics.Reversals.Add(1);
            return new ReversalResponse(r.Id, r.PaymentId, reason, r.ReversedAt);
        }
        catch (Exception)
        {
            try { await tx.RollbackAsync(); } catch { }
            throw;
        }
    }

    // ── daily collection (Asia/Dhaka day, reports never rewritten) ───────────
    public async Task<CollectionResponse> GetCollectionAsync(string branchId, string date,
        int? paymentsPage = null, int? paymentsPageSize = null,
        int? reversalsPage = null, int? reversalsPageSize = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        if (!await db.Branches.AnyAsync(b => b.Id == branchId))
            throw new NotFoundException("Branch not found.");

        var (start, end) = DhakaDayRangeUtc(date);

        var payFilter = db.Payments.AsNoTracking()
            .Where(p => p.BranchId == branchId && p.ReceivedAt >= start && p.ReceivedAt < end);
        // Money totals and counts are for the WHOLE day, independent of paging.
        var collected = await payFilter.SumAsync(p => p.Amount);
        var paymentTotal = await payFilter.CountAsync();
        IQueryable<Payment> payPage = payFilter
            .Include(p => p.Enrollment)
            .OrderBy(p => p.ReceivedAt).ThenBy(p => p.Id);
        if (paymentsPage is not null && paymentsPageSize is not null)
            payPage = payPage.Skip((paymentsPage.Value - 1) * paymentsPageSize.Value).Take(paymentsPageSize.Value);
        var payments = await payPage.ToListAsync();

        // Reversals are counted on the REVERSAL day at the ORIGINAL payment's branch.
        var revFilter = db.Reversals.AsNoTracking()
            .Where(r => r.ReversedAt >= start && r.ReversedAt < end && r.Payment.BranchId == branchId);
        var reversed = await revFilter.SumAsync(r => r.Payment.Amount);
        var reversalTotal = await revFilter.CountAsync();
        IQueryable<Reversal> revPage = revFilter
            .Include(r => r.Payment).ThenInclude(p => p.Enrollment)
            .OrderBy(r => r.ReversedAt).ThenBy(r => r.Id);
        if (reversalsPage is not null && reversalsPageSize is not null)
            revPage = revPage.Skip((reversalsPage.Value - 1) * reversalsPageSize.Value).Take(reversalsPageSize.Value);
        var reversals = await revPage.ToListAsync();

        await tx.CommitAsync();
        return new CollectionResponse(
            branchId, date, "Asia/Dhaka (UTC+6)",
            collected, reversed, collected - reversed,
            payments.Select(p => new CollectionPaymentRow(p.ReceiptNo,
                p.Enrollment?.StudentName ?? "", p.Amount, p.ReceivedAt)).ToList(),
            reversals.Select(r => new CollectionReversalRow(r.Payment.ReceiptNo,
                r.Payment.Enrollment?.StudentName ?? "", r.Payment.Amount, r.ReversedAt, r.Reason)).ToList(),
            paymentTotal, reversalTotal);
    }

    // ── bonus: branch due by program ─────────────────────────────────────────
    public async Task<BranchDueResponse> GetBranchDueAsync(string branchId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId)
                     ?? throw new NotFoundException("Branch not found.");
        var students = await db.Enrollments.AsNoTracking().Include(e => e.TrainingProgram)
            .Where(e => e.BranchId == branchId).ToListAsync();
        var ids = students.Select(e => e.Id).ToList();
        var paidMap = ids.Count == 0 ? new Dictionary<string, long>() : await db.Payments.AsNoTracking()
            .Where(p => ids.Contains(p.EnrollmentId) && !db.Reversals.Any(r => r.PaymentId == p.Id))
            .GroupBy(p => p.EnrollmentId)
            .Select(g => new { g.Key, Paid = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Paid);

        // Group by the FK, not the navigation object: AsNoTracking has no identity
        // resolution, so two rows of the same program are different object instances.
        var groups = students.GroupBy(e => e.ProgramId).Select(g => new ProgramDueRow(
            g.Key, g.First().TrainingProgram?.Name ?? "",
            g.Sum(e => e.TotalPayable - paidMap.GetValueOrDefault(e.Id)),
            g.Count())).ToList();
        await tx.CommitAsync();
        return new BranchDueResponse(branchId, branch.Name, groups.Sum(g => g.Due), groups);
    }
}

public static class DomainErrors
{
    public static void Throw(string code, string message) => throw new LedgerException(code, message);
}

public class LedgerException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
    public virtual int Status => 400;
}

public sealed class NotFoundException(string message) : LedgerException("NOT_FOUND", message)
{
    public override int Status => 404;
}

public sealed class ValidationException(string message) : LedgerException("INVALID_INPUT", message);

public sealed class ConflictException(string code, string message) : LedgerException(code, message)
{
    public override int Status => 409;
}

/// <summary>Brief 1.5: paying more than due is 422, not 409.</summary>
public sealed class OverpaymentException(string message) : LedgerException("OVERPAYMENT", message)
{
    public override int Status => 422;
}
