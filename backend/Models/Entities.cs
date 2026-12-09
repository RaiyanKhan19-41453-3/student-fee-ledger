using System.ComponentModel.DataAnnotations;

namespace Ledger.Models;

/// <summary>A physical collection counter. Code is embedded in receipt numbers.</summary>
public class Branch
{
    public string Id { get; set; } = string.Empty;

    [Required, MaxLength(2)]
    public string Code { get; set; } = string.Empty;   // exactly 2 digits, e.g. "01"

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public BranchReceiptCounter? Counter { get; set; }
}

/// <summary>Per-branch, gap-free sequential receipt counter.</summary>
public class BranchReceiptCounter
{
    public string BranchId { get; set; } = string.Empty;
    public long LastNumber { get; set; }
    public Branch Branch { get; set; } = null!;
}

/// <summary>A training program (e.g. "Web Development - Spring 2027 Batch").</summary>
public class TrainingProgram
{
    public string Id { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Course> Courses { get; set; } = [];
}

/// <summary>A course with a mutable current fee. Enrollments snapshot the fee.</summary>
public class Course
{
    public string Id { get; set; } = string.Empty;

    [Required] public string ProgramId { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    public long FeeAmount { get; set; }   // whole Taka
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public TrainingProgram TrainingProgram { get; set; } = null!;
}

/// <summary>A person. Mobile number is the identity used when admitting:
/// the same mobile always attaches to the same Student row.</summary>
public class Student
{
    public string Id { get; set; } = string.Empty;

    [Required, MaxLength(150)] public string Name { get; set; } = string.Empty;
    [Required, MaxLength(20)] public string Mobile { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Enrollment> Enrollments { get; set; } = [];
}

/// <summary>An enrollment with fee/discount/payable frozen at admission time.</summary>
public class Enrollment
{
    public string Id { get; set; } = string.Empty;

    [Required] public string StudentId { get; set; } = string.Empty;

    // Identity AS ADMITTED. Never updated: receipts and reports must reprint
    // exactly what was recorded, and siblings may share a mobile.
    [Required, MaxLength(150)] public string StudentName { get; set; } = string.Empty;
    [Required, MaxLength(20)] public string Mobile { get; set; } = string.Empty;

    [Required] public string BranchId { get; set; } = string.Empty;   // enrollment branch
    [Required] public string ProgramId { get; set; } = string.Empty;

    [Range(0, 100)] public decimal DiscountPercent { get; set; }      // max 2 decimals

    public long TotalFee { get; set; }        // snapshot sum of course fees
    public long DiscountAmount { get; set; }  // rounded half-up
    public long TotalPayable { get; set; }    // TotalFee - DiscountAmount
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Student Student { get; set; } = null!;
    public Branch Branch { get; set; } = null!;
    public TrainingProgram TrainingProgram { get; set; } = null!;
    public ICollection<EnrollmentCourse> Courses { get; set; } = [];
    public ICollection<Payment> Payments { get; set; } = [];
}

/// <summary>Frozen course fee snapshot for one enrollment line.</summary>
public class EnrollmentCourse
{
    public string Id { get; set; } = string.Empty;
    public string EnrollmentId { get; set; } = string.Empty;
    public string CourseId { get; set; } = string.Empty;
    public string CourseName { get; set; } = string.Empty;
    public long FeeAmount { get; set; }   // snapshot - never changes
    public Enrollment Enrollment { get; set; } = null!;
}

/// <summary>Immutable payment. Corrections are done as reversals only.</summary>
public class Payment
{
    public string Id { get; set; } = string.Empty;
    public string EnrollmentId { get; set; } = string.Empty;

    /// <summary>The branch where money was received (may differ from enrollment branch).</summary>
    public string BranchId { get; set; } = string.Empty;

    public long Amount { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;  // UTC instant; report day = Asia/Dhaka
    public string ReceiptNo { get; set; } = string.Empty;        // exactly 10 digits

    /// <summary>Optional client-supplied key: the same key never creates a second payment.</summary>
    public string? IdempotencyKey { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // Deliberately NO IsReversed column: the Payment row is never mutated.
    // Reversal state is derived solely from the Reversal table.

    public Enrollment Enrollment { get; set; } = null!;
    public Branch Branch { get; set; } = null!;
    public Reversal? Reversal { get; set; }
}

/// <summary>A reversal. One per payment; counted on the reversal day at original branch.</summary>
public class Reversal
{
    public string Id { get; set; } = string.Empty;
    public string PaymentId { get; set; } = string.Empty;
    [Required, MaxLength(300)] public string Reason { get; set; } = string.Empty;
    public DateTime ReversedAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Payment Payment { get; set; } = null!;
}

/// <summary>Consumer dedupe record: an event id handled by a named consumer.</summary>
public class InboxEvent
{
    public string Id { get; set; } = string.Empty;       // event id
    public string Consumer { get; set; } = string.Empty;
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Notification projection from consumed events, queued for an SMS/email sender.</summary>
public class Notification
{
    public string Id { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string Mobile { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Status { get; set; } = "Queued";   // Queued -> Sent | Failed (after max attempts)
    /// <summary>Dispatch claim lease: while future, other dispatch runs skip this row.</summary>
    public DateTime? ClaimUntil { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Transactional outbox - domain events written in the same DB transaction.
/// A production worker would publish to RabbitMQ/Kafka; here it is drained locally.</summary>
public class OutboxEvent
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;

    /// <summary>Payload contract version, so consumers can evolve independently.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Groups events from one user action across services.</summary>
    public string? CorrelationId { get; set; }

    public bool Published { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    /// <summary>Claim lease: while set and future, other publishers skip this row. Null = unclaimed.</summary>
    public DateTime? LeaseUntil { get; set; }
    /// <summary>Set when attempts are exhausted (terminal). Cleared by an operator replay.</summary>
    public DateTime? DeadLetteredAt { get; set; }
    /// <summary>Operator replay audit: how many times this event was manually replayed.</summary>
    public int ReplayCount { get; set; }
    public DateTime? LastReplayedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAt { get; set; }
}
