using System.ComponentModel.DataAnnotations;

namespace Ledger.Dtos;

public record CreateBranchRequest(
    [Required, StringLength(2, MinimumLength = 2)] string Code,
    [Required, StringLength(150, MinimumLength = 1)] string Name);

public record BranchResponse(string Id, string Code, string Name);

public record CourseInput([Required, StringLength(150, MinimumLength = 1)] string Name,
                          // No invented cap: a free course (0) or a very large fee must not
                          // fail validation the brief never specified.
                          [Range(typeof(long), "0", "9223372036854775807")] long FeeAmount);

public record CreateProgramRequest([Required, StringLength(200, MinimumLength = 1)] string Name,
                                   [Required, MinLength(1)] List<CourseInput> Courses);

public record CourseResponse(string Id, string Name, long FeeAmount, DateTime UpdatedAt);

public record ProgramResponse(string Id, string Name, List<CourseResponse> Courses);

public record UpdateCourseFeeRequest([Range(typeof(long), "0", "9223372036854775807")] long FeeAmount);

public record CreateEnrollmentRequest(
    [Required, StringLength(150, MinimumLength = 1)] string StudentName,
    [Required, StringLength(20, MinimumLength = 1)] string Mobile,
    [Required] string BranchId,
    [Required] string ProgramId,
    [Required, MinLength(1)] List<string> CourseIds,
    [Range(0, 100)] decimal DiscountPercent = 0m);

public record EnrollmentCourseResponse(string CourseId, string CourseName, long FeeAmount);

public record EnrollmentResponse(
    string Id, string StudentName, string Mobile,
    string BranchId, string BranchName,
    string ProgramId, string ProgramName,
    decimal DiscountPercent, long TotalFee, long DiscountAmount,
    long TotalPayable, long TotalPaid, long Due, DateTime CreatedAt,
    List<EnrollmentCourseResponse> Courses);

public record StudentSummaryResponse(
    string Id, string StudentName, string Mobile,
    string ProgramName, long TotalPayable, long TotalPaid, long Due);

public record PaymentResponse(
    string Id, string EnrollmentId, string BranchId, long Amount,
    DateTime ReceivedAt, string ReceiptNo, bool IsReversed);

public record CreatePaymentRequest(
    // No practical upper bound: anything above the due must reach the due
    // check and return 422, not a validation 400.
    [Range(typeof(long), "1", "9223372036854775807")] long Amount,
    DateTime? ReceivedAt = null,   // optional; must not be future
    string? BranchId = null);      // alternative to the X-Branch-Id header

public record CreateReversalRequest([Required, StringLength(300, MinimumLength = 2)] string Reason);

public record ReversalResponse(string Id, string PaymentId, string Reason, DateTime ReversedAt);

/// <summary>Everything a printable customer receipt needs (bonus endpoint).</summary>
public record ReceiptResponse(
    string PaymentId, string EnrollmentId, string ReceiptNo,
    string StudentName, string Mobile, string ProgramName,
    string BranchName, string BranchCode,
    long Amount, DateTime ReceivedAt,
    bool IsReversed, string? ReversalReason, DateTime? ReversedAt);

public record StudentDetailResponse(
    EnrollmentResponse Enrollment,
    List<PaymentResponse> Payments,
    List<ReversalResponse> Reversals);

public record CollectionResponse(
    string BranchId, string Date, string TimeZone,
    long TotalCollected, long TotalReversed, long Net,
    List<CollectionPaymentRow> Payments,
    List<CollectionReversalRow> Reversals,
    int PaymentTotal = 0, int ReversalTotal = 0);

public record CollectionPaymentRow(string ReceiptNo, string StudentName, long Amount, DateTime ReceivedAt);

public record CollectionReversalRow(string ReceiptNo, string StudentName, long Amount, DateTime ReversedAt, string Reason);

public record BranchDueResponse(
    string BranchId, string BranchName, long TotalDue,
    List<ProgramDueRow> ByProgram);

public record ProgramDueRow(string ProgramId, string ProgramName, long Due, int Enrollments);

public record ErrorResponse(string Code, string Message);

/// <summary>A terminally failed outbox event (attempts exhausted, never published).</summary>
public record OutboxDeadLetterResponse(
    string Id, string Type, int Attempts, string? LastError,
    DateTime CreatedAt, DateTime? DeadLetteredAt, bool Published,
    int ReplayCount = 0, DateTime? LastReplayedAt = null);
