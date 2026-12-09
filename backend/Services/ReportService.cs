using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;
using static Ledger.Services.LedgerHelpers;

namespace Ledger.Services;

public interface IReportService
{
    Task<CollectionResponse> GetCollectionAsync(string branchId, string date, int? paymentsPage = null, int? paymentsPageSize = null, int? reversalsPage = null, int? reversalsPageSize = null);
    Task<BranchDueResponse> GetBranchDueAsync(string branchId);
}

public sealed class ReportService(LedgerDbContext db) : IReportService
{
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
