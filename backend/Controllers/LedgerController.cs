using Ledger.Dtos;
using Ledger.Services;
using Microsoft.AspNetCore.Mvc;

namespace Ledger.Controllers;

[ApiController]
public sealed class LedgerController(ILedgerService svc) : ControllerBase
{
    // 1–2 branches
    [HttpPost("/branches")]
    public async Task<IActionResult> CreateBranch([FromBody] CreateBranchRequest req)
        => StatusCode(201, await svc.CreateBranchAsync(req));

    [HttpGet("/branches")]
    public async Task<IActionResult> Branches() => Ok(await svc.GetBranchesAsync());

    // 3–4 programs
    [HttpPost("/programs")]
    public async Task<IActionResult> CreateProgram([FromBody] CreateProgramRequest req)
        => StatusCode(201, await svc.CreateProgramAsync(req));

    [HttpGet("/programs")]
    public async Task<IActionResult> Programs() => Ok(await svc.GetProgramsAsync());

    // 5 course fee
    [HttpPatch("/courses/{courseId}")]
    public async Task<IActionResult> PatchCourse(string courseId, [FromBody] UpdateCourseFeeRequest req)
    {
        var r = await svc.UpdateCourseFeeAsync(courseId, req);
        return r is null ? NotFound(new { error = "NOT_FOUND", message = "Course not found." }) : Ok(r);
    }

    // 6–8 students
    [HttpPost("/students")]
    public async Task<IActionResult> Enroll([FromBody] CreateEnrollmentRequest req)
        => StatusCode(201, await svc.EnrollAsync(req));

    [HttpGet("/students")]
    public async Task<IActionResult> Students([FromQuery] string? search,
        [FromQuery] int? page, [FromQuery] int? pageSize)
    {
        if (page is < 1 || pageSize is < 1 or > 200)
            return BadRequest(new { error = "INVALID_INPUT", message = "page must be >= 1 and pageSize between 1 and 200." });
        var (items, total) = await svc.GetStudentsAsync(search, page, pageSize);
        // Same array body as the brief requires; the total is metadata.
        Response.Headers["X-Total-Count"] = total.ToString();
        return Ok(items);
    }

    [HttpGet("/students/{studentId}")]
    public async Task<IActionResult> Student(string studentId) => Ok(await svc.GetStudentAsync(studentId));

    // 9 payment (branch comes from X-Branch-Id header - cashier's selected branch)
    [HttpPost("/students/{studentId}/payments")]
    public async Task<IActionResult> Pay(string studentId, [FromBody] CreatePaymentRequest req)
    {
        var branchId = Request.Headers["X-Branch-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(branchId))
            return BadRequest(new { error = "MISSING_BRANCH", message = "X-Branch-Id header is required." });
        var idempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        var result = await svc.PayAsync(studentId, branchId.Trim(), req, idempotencyKey);
        // A replay of the same key returns the original payment with 200.
        return result.Replayed ? Ok(result.Payment) : StatusCode(201, result.Payment);
    }

    // 10 reversal
    [HttpPost("/payments/{paymentId}/reversal")]
    public async Task<IActionResult> Reverse(string paymentId, [FromBody] CreateReversalRequest req)
        => StatusCode(201, await svc.ReverseAsync(paymentId, req));

    // 11 daily collection
    [HttpGet("/branches/{branchId}/collections")]
    public async Task<IActionResult> Collection(string branchId, [FromQuery] string date)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            return BadRequest(new { error = "INVALID_DATE", message = "date must be YYYY-MM-DD." });
        return Ok(await svc.GetCollectionAsync(branchId, date));
    }

    // bonus branch due report
    [HttpGet("/branches/{branchId}/dues")]
    public async Task<IActionResult> BranchDues(string branchId) => Ok(await svc.GetBranchDueAsync(branchId));

    // bonus receipt reprint
    [HttpGet("/receipts/{receiptNo}")]
    public async Task<IActionResult> Receipt(string receiptNo) => Ok(await svc.GetReceiptAsync(receiptNo));
}
