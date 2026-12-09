using Ledger.Dtos;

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

/// <summary>Facade over the per-aggregate services; the controller depends only on this surface.</summary>
public sealed class LedgerService(ISetupService setup, IEnrollmentService enrollments, IPaymentService payments, IReportService reports)
    : ILedgerService
{
    public Task<BranchResponse> CreateBranchAsync(CreateBranchRequest req) => setup.CreateBranchAsync(req);
    public Task<List<BranchResponse>> GetBranchesAsync() => setup.GetBranchesAsync();
    public Task<ProgramResponse> CreateProgramAsync(CreateProgramRequest req) => setup.CreateProgramAsync(req);
    public Task<(List<ProgramResponse> Items, int Total)> GetProgramsAsync(int? page = null, int? pageSize = null) => setup.GetProgramsAsync(page, pageSize);
    public Task<ProgramResponse?> UpdateCourseFeeAsync(string courseId, UpdateCourseFeeRequest req) => setup.UpdateCourseFeeAsync(courseId, req);
    public Task<EnrollmentResponse> EnrollAsync(CreateEnrollmentRequest req) => enrollments.EnrollAsync(req);
    public Task<(List<StudentSummaryResponse> Items, int Total)> GetStudentsAsync(string? search, int? page = null, int? pageSize = null) => enrollments.GetStudentsAsync(search, page, pageSize);
    public Task<(StudentDetailResponse Detail, int PaymentsTotal)> GetStudentAsync(string studentId, int? paymentsPage = null, int? paymentsPageSize = null) => enrollments.GetStudentAsync(studentId, paymentsPage, paymentsPageSize);
    public Task<PaymentResult> PayAsync(string studentId, string branchId, CreatePaymentRequest req, string? idempotencyKey = null) => payments.PayAsync(studentId, branchId, req, idempotencyKey);
    public Task<ReversalResponse> ReverseAsync(string paymentId, CreateReversalRequest req) => payments.ReverseAsync(paymentId, req);
    public Task<CollectionResponse> GetCollectionAsync(string branchId, string date, int? paymentsPage = null, int? paymentsPageSize = null, int? reversalsPage = null, int? reversalsPageSize = null) => reports.GetCollectionAsync(branchId, date, paymentsPage, paymentsPageSize, reversalsPage, reversalsPageSize);
    public Task<BranchDueResponse> GetBranchDueAsync(string branchId) => reports.GetBranchDueAsync(branchId);
    public Task<ReceiptResponse> GetReceiptAsync(string receiptNo) => payments.GetReceiptAsync(receiptNo);
}
