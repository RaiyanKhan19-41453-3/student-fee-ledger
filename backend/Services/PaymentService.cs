using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Ledger.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using static Ledger.Services.LedgerHelpers;

namespace Ledger.Services;

public interface IPaymentService
{
    Task<PaymentResult> PayAsync(string studentId, string branchId, CreatePaymentRequest req, string? idempotencyKey = null);
    Task<ReversalResponse> ReverseAsync(string paymentId, CreateReversalRequest req);
    Task<ReceiptResponse> GetReceiptAsync(string receiptNo);
}

public sealed class PaymentService(LedgerDbContext db, IHubContext<LedgerHub> hub, ILogger<PaymentService> logger) : IPaymentService
{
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
            // FromSqlRaw (not Interpolated): the table identifier comes from EF metadata and
            // cannot be a bound parameter; the id value below IS a parameter ({0}).
#pragma warning disable EF1002
            var locked = await db.Enrollments.FromSqlRaw(
                $"SELECT * FROM {QuotedTable<Enrollment>(db)} WHERE \"Id\" = {{0}} FOR UPDATE", studentId).FirstOrDefaultAsync();
#pragma warning restore EF1002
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
#pragma warning disable EF1002
            var counter = await db.Counters.FromSqlRaw(
                $"SELECT * FROM {QuotedTable<BranchReceiptCounter>(db)} WHERE \"BranchId\" = {{0}} FOR UPDATE", branchId).FirstOrDefaultAsync();
#pragma warning restore EF1002
            if (counter is null) { await tx.RollbackAsync(); throw new NotFoundException("Branch counter not found."); }
            // 2-digit branch code + 8-digit sequence = exactly 10 digits. Refuse
            // rather than silently issue an 11-digit receipt at 100 million.
            if (counter.LastNumber >= 99_999_999)
            { await tx.RollbackAsync(); throw new ConflictException("RECEIPT_EXHAUSTED", "Receipt sequence for this branch is exhausted."); }
            counter.LastNumber += 1;
            var branch = await db.Branches.FirstAsync(b => b.Id == branchId);

            var payment = new Payment
            {
                Id = NewId("pa_"),
                EnrollmentId = studentId,
                BranchId = branchId,
                Amount = req.Amount,
                ReceivedAt = receivedAt,
                IdempotencyKey = idempotencyKey,
                ReceiptNo = branch.Code + counter.LastNumber.ToString("D8")
            };
            db.Payments.Add(payment);
            await db.OutboxAsync("PaymentReceived",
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
            await LedgerLive.NotifyAsync(hub, branchId, "PaymentReceived", logger);

            return new PaymentResult(new PaymentResponse(payment.Id, studentId, branchId, payment.Amount,
                payment.ReceivedAt, payment.ReceiptNo, false), false);
        }
        catch (Exception)
        {
            try { await tx.RollbackAsync(); } catch (Exception rollbackEx) { logger.LogDebug(rollbackEx, "Rollback after a failed payment/reversal also failed"); }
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
#pragma warning disable EF1002
            await db.Enrollments.FromSqlRaw(
                $"SELECT * FROM {QuotedTable<Enrollment>(db)} WHERE \"Id\" = {{0}} FOR UPDATE", payment.EnrollmentId).FirstAsync();
#pragma warning restore EF1002

            if (await db.Reversals.AnyAsync(r => r.PaymentId == paymentId))
            { await tx.RollbackAsync(); throw new ConflictException("ALREADY_REVERSED", "This payment was already reversed."); }

            var r = new Reversal
            {
                Id = NewId("rv_"),
                PaymentId = paymentId,
                Reason = reason,
                ReversedAt = DateTime.UtcNow
            };
            db.Reversals.Add(r);
            // The Payment row is NEVER touched - not even a flag. Its reversal
            // status is derived from this Reversal row everywhere it is read.
            await db.OutboxAsync("PaymentReversed",
                new
                {
                    reversalId = r.Id,
                    paymentId,
                    studentId = payment.EnrollmentId,
                    branchId = payment.BranchId,
                    amount = payment.Amount,
                    receiptNo = payment.ReceiptNo,
                    reversedAt = r.ReversedAt
                }, r.Id);

            await db.SaveChangesAsync();
            await tx.CommitAsync();

            LedgerMetrics.Reversals.Add(1);
            await LedgerLive.NotifyAsync(hub, payment.BranchId, "PaymentReversed", logger);
            return new ReversalResponse(r.Id, r.PaymentId, reason, r.ReversedAt);
        }
        catch (Exception)
        {
            try { await tx.RollbackAsync(); } catch (Exception rollbackEx) { logger.LogDebug(rollbackEx, "Rollback after a failed payment/reversal also failed"); }
            throw;
        }
    }
}
