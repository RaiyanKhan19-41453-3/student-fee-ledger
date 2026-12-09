using Ledger.Models;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Data;

public class LedgerDbContext(DbContextOptions<LedgerDbContext> options) : DbContext(options)
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<BranchReceiptCounter> Counters => Set<BranchReceiptCounter>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<TrainingProgram> Programs => Set<TrainingProgram>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<EnrollmentCourse> EnrollmentCourses => Set<EnrollmentCourse>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Reversal> Reversals => Set<Reversal>();
    public DbSet<OutboxEvent> Outbox => Set<OutboxEvent>();
    public DbSet<InboxEvent> Inbox => Set<InboxEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        mb.Entity<Branch>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(2).IsFixedLength();
        });

        mb.Entity<BranchReceiptCounter>(e =>
        {
            e.HasKey(x => x.BranchId);
            e.HasOne(x => x.Branch).WithOne(b => b.Counter)
             .HasForeignKey<BranchReceiptCounter>(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<TrainingProgram>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Name).IsUnique(); });

        mb.Entity<Course>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ProgramId, x.Name }).IsUnique();
            e.HasOne(x => x.TrainingProgram).WithMany(p => p.Courses)
             .HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<Student>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Mobile).IsUnique();   // mobile is the person's identity
            e.HasIndex(x => x.Name);
        });

        mb.Entity<Enrollment>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.StudentId);
            // Trigram indexes backing case-insensitive substring search (see TrigramSearchIndexes migration).
            e.HasIndex(x => x.StudentName).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasIndex(x => x.Mobile).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.HasOne(x => x.Student).WithMany(s => s.Enrollments)
             .HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.TrainingProgram).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<EnrollmentCourse>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EnrollmentId);
            e.HasOne(x => x.Enrollment).WithMany(en => en.Courses)
             .HasForeignKey(x => x.EnrollmentId).OnDelete(DeleteBehavior.Cascade);
            // Referential integrity: a snapshot line always points at a real course.
            e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<Payment>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EnrollmentId);
            e.HasIndex(x => new { x.BranchId, x.ReceivedAt });       // daily collection
            e.HasIndex(x => x.ReceiptNo).IsUnique();                 // global uniqueness
            e.HasIndex(x => x.IdempotencyKey).IsUnique();            // NULLs are multiple in PostgreSQL
            e.HasOne(x => x.Enrollment).WithMany(en => en.Payments)
             .HasForeignKey(x => x.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<Reversal>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.PaymentId).IsUnique();                  // one reversal only
            e.HasIndex(x => x.ReversedAt);                            // daily collection
            e.HasOne(x => x.Payment).WithOne(p => p.Reversal)
             .HasForeignKey<Reversal>(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<OutboxEvent>(e =>
        {
            e.HasKey(x => x.Id);
            // The worker only reads unpublished events, oldest first. A partial
            // index stays small instead of indexing every published row forever.
            e.HasIndex(x => x.CreatedAt)
             .HasFilter("\"Published\" = false")
             .HasDatabaseName("IX_Outbox_Unpublished_CreatedAt");
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.Property(x => x.LastError).HasMaxLength(500);
        });

        mb.Entity<InboxEvent>(e => e.HasKey(x => new { x.Id, x.Consumer }));

        mb.Entity<Notification>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EventId).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
    }
}
