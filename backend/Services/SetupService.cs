using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;
using static Ledger.Services.LedgerHelpers;

namespace Ledger.Services;

public interface ISetupService
{
    Task<BranchResponse> CreateBranchAsync(CreateBranchRequest req);
    Task<List<BranchResponse>> GetBranchesAsync();
    Task<ProgramResponse> CreateProgramAsync(CreateProgramRequest req);
    Task<(List<ProgramResponse> Items, int Total)> GetProgramsAsync(int? page = null, int? pageSize = null);
    Task<ProgramResponse?> UpdateCourseFeeAsync(string courseId, UpdateCourseFeeRequest req);
}

public sealed class SetupService(LedgerDbContext db, ICacheService cache) : ISetupService
{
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
}
