using System.Net;
using System.Security.Cryptography;
using System.Text;
using Ledger.Dtos;
using Ledger.Services;
using Microsoft.AspNetCore.Mvc;

namespace Ledger.Controllers;

[ApiController]
public sealed class LedgerController(ILedgerService svc, IOpsService ops, IConfiguration config) : ControllerBase
{
    // Ops endpoints are not part of the no-login cashier workflow: when OPS_TOKEN
    // (or Ops:Token) is configured, require it via X-Ops-Token (constant-time
    // compare over hashes); when unset, loopback only - the same posture as the
    // Hangfire dashboard. In Compose the caller arrives via the balancer (not
    // loopback), so set OPS_TOKEN for any non-local use.
    bool OpsAuthorized()
    {
        var token = Environment.GetEnvironmentVariable("OPS_TOKEN") ?? config["Ops:Token"];
        if (!string.IsNullOrWhiteSpace(token))
        {
            var supplied = Request.Headers["X-Ops-Token"].FirstOrDefault();
            if (string.IsNullOrEmpty(supplied)) return false;
            var a = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            var b = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
            return CryptographicOperations.FixedTimeEquals(a, b);
        }
        var remote = HttpContext.Connection.RemoteIpAddress;
        return remote is null || IPAddress.IsLoopback(remote);
    }

    IActionResult? OpsDenied() => OpsAuthorized()
        ? null
        : Unauthorized(new { error = "UNAUTHORIZED", message = "Ops endpoints require the X-Ops-Token header (OPS_TOKEN) or a loopback connection." });
    // Optional paging: both parameters or neither, page >= 1, pageSize 1..200.
    static bool BadPaging(int? page, int? pageSize) =>
        page.HasValue != pageSize.HasValue || page is < 1 || pageSize is < 1 or > 200;

    static object PagingError => new
    {
        error = "INVALID_INPUT",
        message = "page and pageSize must be provided together; page >= 1 and pageSize between 1 and 200."
    };

    // 1-2 branches
    [HttpPost("/branches")]
    public async Task<IActionResult> CreateBranch([FromBody] CreateBranchRequest req)
        => StatusCode(201, await svc.CreateBranchAsync(req));

    [HttpGet("/branches")]
    public async Task<IActionResult> Branches() => Ok(await svc.GetBranchesAsync());

    // 3-4 programs
    [HttpPost("/programs")]
    public async Task<IActionResult> CreateProgram([FromBody] CreateProgramRequest req)
        => StatusCode(201, await svc.CreateProgramAsync(req));

    [HttpGet("/programs")]
    public async Task<IActionResult> Programs([FromQuery] int? page, [FromQuery] int? pageSize)
    {
        if (BadPaging(page, pageSize)) return BadRequest(PagingError);
        var (items, total) = await svc.GetProgramsAsync(page, pageSize);
        Response.Headers["X-Total-Count"] = total.ToString();
        return Ok(items);
    }

    // 5 course fee
    [HttpPatch("/courses/{courseId}")]
    public async Task<IActionResult> PatchCourse(string courseId, [FromBody] UpdateCourseFeeRequest req)
    {
        var r = await svc.UpdateCourseFeeAsync(courseId, req);
        return r is null ? NotFound(new { error = "NOT_FOUND", message = "Course not found." }) : Ok(r);
    }

    // 6-8 students
    [HttpPost("/students")]
    public async Task<IActionResult> Enroll([FromBody] CreateEnrollmentRequest req)
        => StatusCode(201, await svc.EnrollAsync(req));

    [HttpGet("/students")]
    public async Task<IActionResult> Students([FromQuery] string? search,
        [FromQuery] int? page, [FromQuery] int? pageSize)
    {
        if (BadPaging(page, pageSize)) return BadRequest(PagingError);
        var (items, total) = await svc.GetStudentsAsync(search, page, pageSize);
        // Same array body as the brief requires; the total is metadata.
        Response.Headers["X-Total-Count"] = total.ToString();
        return Ok(items);
    }

    [HttpGet("/students/{studentId}")]
    public async Task<IActionResult> Student(string studentId,
        [FromQuery] int? paymentsPage, [FromQuery] int? paymentsPageSize)
    {
        if (BadPaging(paymentsPage, paymentsPageSize)) return BadRequest(PagingError);
        var (detail, total) = await svc.GetStudentAsync(studentId, paymentsPage, paymentsPageSize);
        Response.Headers["X-Payments-Total-Count"] = total.ToString();
        return Ok(detail);
    }

    // 9 payment (branch comes from X-Branch-Id header - cashier's selected branch)
    [HttpPost("/students/{studentId}/payments")]
    public async Task<IActionResult> Pay(string studentId, [FromBody] CreatePaymentRequest req)
    {
        // The brief does not fix how the branch is sent: accept the header or the body.
        // Send neither and the service falls back to the enrollment's branch.
        var branchId = Request.Headers["X-Branch-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(branchId)) branchId = req.BranchId;
        var idempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        var result = await svc.PayAsync(studentId, (branchId ?? "").Trim(), req, idempotencyKey);
        // A replay of the same key returns the original payment with 200.
        return result.Replayed ? Ok(result.Payment) : StatusCode(201, result.Payment);
    }

    // 10 reversal
    [HttpPost("/payments/{paymentId}/reversal")]
    public async Task<IActionResult> Reverse(string paymentId, [FromBody] CreateReversalRequest req)
        => StatusCode(201, await svc.ReverseAsync(paymentId, req));

    // 11 daily collection
    [HttpGet("/branches/{branchId}/collections")]
    public async Task<IActionResult> Collection(string branchId, [FromQuery] string date,
        [FromQuery] int? paymentsPage, [FromQuery] int? paymentsPageSize,
        [FromQuery] int? reversalsPage, [FromQuery] int? reversalsPageSize)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _))
            return BadRequest(new { error = "INVALID_DATE", message = "date must be YYYY-MM-DD." });
        if (BadPaging(paymentsPage, paymentsPageSize) || BadPaging(reversalsPage, reversalsPageSize))
            return BadRequest(PagingError);
        return Ok(await svc.GetCollectionAsync(branchId, date,
            paymentsPage, paymentsPageSize, reversalsPage, reversalsPageSize));
    }

    // bonus branch due report
    [HttpGet("/branches/{branchId}/dues")]
    public async Task<IActionResult> BranchDues(string branchId) => Ok(await svc.GetBranchDueAsync(branchId));

    // bonus receipt reprint
    [HttpGet("/receipts/{receiptNo}")]
    public async Task<IActionResult> Receipt(string receiptNo) => Ok(await svc.GetReceiptAsync(receiptNo));

    // ops: terminal outbox failures (visibility + controlled replay, id preserved)
    [HttpGet("/ops/outbox/dead-letters")]
    public async Task<IActionResult> DeadLetters() => OpsDenied() ?? Ok(await ops.GetDeadLettersAsync());

    [HttpPost("/ops/outbox/{eventId}/replay")]
    public async Task<IActionResult> ReplayOutbox(string eventId) => OpsDenied() ?? Ok(await ops.ReplayAsync(eventId));
}
