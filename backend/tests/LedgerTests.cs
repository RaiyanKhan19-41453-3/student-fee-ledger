using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Ledger.Services;
using Hangfire;
using Ledger.Hubs;
using Ledger.Services.Messaging;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using RabbitMQ.Client;
using StackExchange.Redis;
using Xunit;

namespace Ledger.Tests;

[CollectionDefinition("Ledger", DisableParallelization = true)]
public class LedgerCollection;

[Collection("Ledger")]
public class LedgerTests : IClassFixture<LedgerFixture>, IDisposable
{
    readonly WebApplicationFactory<Program> _factory;
    readonly string _connectionString;

    public LedgerTests(LedgerFixture fixture)
    {
        _connectionString = fixture.ConnectionString;
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", fixture.ConnectionString);
        // Keep messaging failure tests fast.
        Environment.SetEnvironmentVariable("Messaging__MaxRetries", "1");
        Environment.SetEnvironmentVariable("Messaging__RetryBaseSeconds", "1");
        _factory = new WebApplicationFactory<Program>();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        db.Database.Migrate();
        // clean slate for repeatable local runs
        db.Outbox.RemoveRange(db.Outbox);
        db.Reversals.RemoveRange(db.Reversals);
        db.Payments.RemoveRange(db.Payments);
        db.EnrollmentCourses.RemoveRange(db.EnrollmentCourses);
        db.Enrollments.RemoveRange(db.Enrollments);
        db.Students.RemoveRange(db.Students);
        db.Courses.RemoveRange(db.Courses);
        db.Programs.RemoveRange(db.Programs);
        db.Counters.RemoveRange(db.Counters);
        db.Branches.RemoveRange(db.Branches);
        db.SaveChanges();
    }

    HttpClient Client() => _factory.CreateClient();

    // Each test builds its own host; dispose it so its workers stop.
    public void Dispose() => _factory.Dispose();

    static int _code = 10;
    // Branch codes are exactly 2 digits: wrap inside 10..99 instead of
    // eventually producing a 3-digit code as more tests are added.
    static string NextCode() => (10 + (Interlocked.Increment(ref _code) % 90)).ToString("D2");

    async Task<string> NewBranchAsync(HttpClient c, string? code = null)
    {
        var r = await c.PostAsJsonAsync("/branches", new
        {
            code = code ?? NextCode(),
            name = "Branch " + Guid.NewGuid().ToString("N")[..8]
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<BranchResp>())!.Id;
    }

    async Task<(string programId, string c1, string c2)> NewProgramAsync(HttpClient c)
    {
        var r = await c.PostAsJsonAsync("/programs", new
        {
            name = "Program " + Guid.NewGuid().ToString("N")[..8],
            courses = new[] { new { name = "Frontend", feeAmount = 1000 }, new { name = "Backend", feeAmount = 2000 } }
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var p = (await r.Content.ReadFromJsonAsync<ProgramResp>())!;
        return (p.Id, p.Courses[0].Id, p.Courses[1].Id);
    }

    async Task<string> NewStudentAsync(HttpClient c, string branchId, string programId, string[] courseIds, decimal discount = 0)
    {
        var r = await c.PostAsJsonAsync("/students", new
        {
            studentName = "Student " + Guid.NewGuid().ToString("N")[..8],
            mobile = "017" + Random.Shared.Next(10000000, 99999999),
            branchId,
            programId,
            courseIds,
            discountPercent = discount
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<EnrollResp>())!.Id;
    }

    async Task<PaymentResp> PayAsync(HttpClient c, string studentId, string branchId, long amount, DateTime? at = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{studentId}/payments")
        {
            Content = JsonContent.Create(new { amount, receivedAt = at })
        };
        req.Headers.Add("X-Branch-Id", branchId);
        var r = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<PaymentResp>())!;
    }

    // ── money rules ──
    [Fact]
    public async Task DiscountRoundsHalfUp_AndFeeSnapshotImmuneToLaterChange()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, c2) = await NewProgramAsync(c);
        // 1000+2000=3000; 25% = 750 exact
        var sid = await NewStudentAsync(c, b, p, [c1, c2], 25m);
        var detail = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Equal(3000, detail!.Enrollment.TotalFee);
        Assert.Equal(750, detail.Enrollment.DiscountAmount);
        Assert.Equal(2250, detail.Enrollment.TotalPayable);
        // Deterministic course order (alphabetical), not EF collection order.
        Assert.Equal(new[] { "Backend", "Frontend" }, detail.Enrollment.Courses.Select(x => x.CourseName));

        // change course fee - old enrollment must not change
        var patch = await c.PatchAsJsonAsync($"/courses/{c1}", new { feeAmount = 9999 });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var again = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Equal(2250, again!.Enrollment.TotalPayable);
        var snap = Assert.Single(again.Enrollment.Courses, x => x.CourseName == "Frontend");
        Assert.Equal(1000, snap.FeeAmount);
    }

    [Fact]
    public async Task DiscountHalfPointRoundsUp()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        // fee 1000, discount 8.75% = 87.5 -> 88
        var r = await c.PostAsJsonAsync("/programs", new
        {
            name = "Half " + Guid.NewGuid().ToString("N")[..8],
            courses = new[] { new { name = "Course C", feeAmount = 1000 } }
        });
        var p = (await r.Content.ReadFromJsonAsync<ProgramResp>())!;
        var sid = await NewStudentAsync(c, b, p.Id, [p.Courses[0].Id], 8.75m);
        var raw = await c.GetStringAsync($"/students/{sid}");
        var d = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.True(d?.Enrollment is not null, raw);
        Assert.Equal(88, d!.Enrollment.DiscountAmount);
        Assert.Equal(912, d.Enrollment.TotalPayable);
    }

    // ── receipt numbering ──
    [Fact]
    public async Task ReceiptNumbersAreTenDigitsBranchCodedSequentialAndUnique()
    {
        using var c = Client();
        var b1 = await NewBranchAsync(c, "91");
        var b2 = await NewBranchAsync(c, "92");
        var (p, c1, _) = await NewProgramAsync(c);
        var s1 = await NewStudentAsync(c, b1, p, [c1]);
        var s2 = await NewStudentAsync(c, b2, p, [c1]);

        var r1 = await PayAsync(c, s1, b1, 100);
        var r2 = await PayAsync(c, s1, b1, 200);
        var r3 = await PayAsync(c, s2, b2, 100);

        Assert.Equal(10, r1.ReceiptNo.Length);
        Assert.StartsWith("91", r1.ReceiptNo);
        Assert.StartsWith("92", r3.ReceiptNo);
        Assert.Equal(long.Parse(r1.ReceiptNo[2..]) + 1, long.Parse(r2.ReceiptNo[2..]));

        // failed overpayment must NOT burn a number
        var before = long.Parse(r2.ReceiptNo[2..]);
        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{s1}/payments")
        { Content = JsonContent.Create(new { amount = 100000 }) };
        req.Headers.Add("X-Branch-Id", b1);
        var fail = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, fail.StatusCode);
        var r4 = await PayAsync(c, s1, b1, 100);
        Assert.Equal(before + 1, long.Parse(r4.ReceiptNo[2..]));
    }

    [Fact]
    public async Task ConcurrentPayments_NoDuplicateReceipts_NoOverbooking()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]); // payable 1000

        var clients = Enumerable.Range(0, 40).Select(_ => Client()).ToArray();
        var tasks = clients.Select(x =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{sid}/payments")
            { Content = JsonContent.Create(new { amount = 100 }) };
            req.Headers.Add("X-Branch-Id", b);
            return x.SendAsync(req);
        });
        var results = await Task.WhenAll(tasks);
        Assert.Equal(10, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        var codes = results.GroupBy(r => r.StatusCode).Select(g => $"{g.Key}:{g.Count()}").ToList();
        Assert.True(results.All(r => r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.UnprocessableEntity),
            "unexpected statuses: " + string.Join(",", codes));
        Assert.Equal(30, results.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        var detail = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Equal(1000, detail!.Enrollment.TotalPaid);
        Assert.Equal(0, detail.Enrollment.Due);
    }

    [Fact]
    public async Task ConcurrentPaymentsAcrossBranches_NoDuplicateReceiptNumbers()
    {
        using var c = Client();
        var b1 = await NewBranchAsync(c, "93");
        var b2 = await NewBranchAsync(c, "94");
        var (p, c1, _) = await NewProgramAsync(c);
        var s1 = await NewStudentAsync(c, b1, p, [c1]);
        var s2 = await NewStudentAsync(c, b2, p, [c1]);

        var tasks = new List<Task<HttpResponseMessage>>();
        for (int i = 0; i < 30; i++)
        {
            var branch = i % 2 == 0 ? b1 : b2;
            var student = i % 2 == 0 ? s1 : s2;
            var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{student}/payments")
            { Content = JsonContent.Create(new { amount = 25 }) };
            req.Headers.Add("X-Branch-Id", branch);
            tasks.Add(c.SendAsync(req));
        }
        var res = await Task.WhenAll(tasks);
        Assert.All(res, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var nums = new List<string>();
        foreach (var r in res) nums.Add((await r.Content.ReadFromJsonAsync<PaymentResp>())!.ReceiptNo);
        Assert.Equal(nums.Count, nums.Distinct().Count());
        Assert.All(nums, n => Assert.Equal(10, n.Length));
    }

    // ── reversal ──
    [Fact]
    public async Task ReverseOnce_ReceiptNeverReused_ReportsByDhakaDay()
    {
        using var c = Client();
        var b = await NewBranchAsync(c, "95");
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var pay = await PayAsync(c, sid, b, 500);
        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).ToString("yyyy-MM-dd");

        var reportBefore = await c.GetFromJsonAsync<CollectionResp>($"/branches/{b}/collections?date={day}");
        Assert.Contains(reportBefore!.Payments, x => x.ReceiptNo == pay.ReceiptNo);

        var rev = await c.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Wrong student" });
        Assert.Equal(HttpStatusCode.Created, rev.StatusCode);
        var second = await c.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Again" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var after = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Equal(1000, after!.Enrollment.Due);
        Assert.True(after.Payments[0].IsReversed);

        // reversal is counted on reversal day as negative; report shape stays stable
        var reportAfter = await c.GetFromJsonAsync<CollectionResp>($"/branches/{b}/collections?date={day}");
        Assert.Equal(reportBefore.TotalCollected, reportAfter!.TotalCollected);
        Assert.Contains(reportAfter.Reversals, x => x.ReceiptNo == pay.ReceiptNo);
    }

    [Fact]
    public async Task FutureReceivedAt_Rejected()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{sid}/payments")
        { Content = JsonContent.Create(new { amount = 100, receivedAt = DateTime.UtcNow.AddDays(1) }) };
        req.Headers.Add("X-Branch-Id", b);
        var r = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task StudentSearch_IsCaseInsensitiveAndMatchesPartialMobile()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var mobile = "018" + Random.Shared.Next(10000000, 99999999);
        var created = await c.PostAsJsonAsync("/students", new
        {
            studentName = "MixedCase Seeker",
            mobile,
            branchId = b,
            programId = p,
            courseIds = new[] { c1 },
            discountPercent = 0
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var byName = await c.GetFromJsonAsync<List<StudentSummary>>("/students?search=mixedcase seeker");
        Assert.Contains(byName!, s => s.Mobile == mobile);
        var byPartialPhone = await c.GetFromJsonAsync<List<StudentSummary>>($"/students?search={mobile[3..7]}");
        Assert.Contains(byPartialPhone!, s => s.Mobile == mobile);
    }

    [Fact]
    public async Task ReceivedAtWithOffset_IsStoredAsTheSameUtcInstant()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{sid}/payments")
        { Content = JsonContent.Create(new { amount = 100, receivedAt = "2020-01-02T03:04:05+06:00" }) };
        req.Headers.Add("X-Branch-Id", b);
        var r = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var pay = (await r.Content.ReadFromJsonAsync<PaymentResp>())!;
        // 2020-01-02 03:04:05 at +06:00 is 2020-01-01 21:04:05 UTC, whatever the server timezone.
        Assert.Equal(new DateTime(2020, 1, 1, 21, 4, 5, DateTimeKind.Utc), pay.ReceivedAt.ToUniversalTime());
    }

    [Fact]
    public async Task ConcurrentReversals_OnlyOneSucceeds()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var pay = await PayAsync(c, sid, b, 300);

        var clients = Enumerable.Range(0, 10).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select(x =>
            x.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Concurrent double submit" })));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var detail = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Single(detail!.Payments, x => x.IsReversed);
        Assert.Equal(1000, detail.Enrollment.Due);
    }

    // ── cross-day reporting (the subtle brief rule) ──
    [Fact]
    public async Task ReversalOnLaterDay_IsCountedOnReversalDayAtOriginalBranch()
    {
        using var c = Client();
        var b = await NewBranchAsync(c, "96");
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        // Backdating is allowed (late data entry), so this payment can be dated
        // 30h ago even though the enrollment was just created.
        var paidInstant = DateTime.UtcNow.AddHours(-30);   // definitely a previous Dhaka day
        var pay = await PayAsync(c, sid, b, 500, paidInstant);
        var payDay = DateOnly.FromDateTime(paidInstant.AddHours(6)).ToString("yyyy-MM-dd");
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).ToString("yyyy-MM-dd");
        Assert.NotEqual(payDay, today);

        var oldBefore = await c.GetFromJsonAsync<CollectionResp>($"/branches/{b}/collections?date={payDay}");
        Assert.Contains(oldBefore!.Payments, x => x.ReceiptNo == pay.ReceiptNo);
        Assert.Empty(oldBefore.Reversals);

        var rev = await c.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Wrong student" });
        Assert.Equal(HttpStatusCode.Created, rev.StatusCode);

        // the past day's report is unchanged
        var oldAfter = await c.GetFromJsonAsync<CollectionResp>($"/branches/{b}/collections?date={payDay}");
        Assert.Equal(oldBefore.TotalCollected, oldAfter!.TotalCollected);
        Assert.Empty(oldAfter.Reversals);

        // the reversal day's report at the ORIGINAL branch carries the negative entry
        var todayReport = await c.GetFromJsonAsync<CollectionResp>($"/branches/{b}/collections?date={today}");
        Assert.Contains(todayReport!.Reversals, x => x.ReceiptNo == pay.ReceiptNo);
        Assert.Equal(500, todayReport.TotalReversed);
    }

    [Fact]
    public async Task PaymentRowRemainsByteForByteImmutableAfterReversal()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var pay = await PayAsync(c, sid, b, 500);

        static string Snapshot(Payment x) =>
            $"{x.Id}|{x.EnrollmentId}|{x.BranchId}|{x.Amount}|{x.ReceivedAt:O}|{x.ReceiptNo}|{x.CreatedAt:O}";

        string before;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
            before = Snapshot(await db.Payments.AsNoTracking().FirstAsync(x => x.Id == pay.Id));
            // no status column exists at all - reversal state lives only in Reversals
            Assert.Null(db.Model.FindEntityType(typeof(Payment))!.FindProperty("IsReversed"));
        }

        var r = await c.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Mistake" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
            Assert.Equal(before, Snapshot(await db.Payments.AsNoTracking().FirstAsync(x => x.Id == pay.Id)));
            Assert.Equal(1, await db.Reversals.CountAsync(x => x.PaymentId == pay.Id));
        }
    }

    [Fact]
    public async Task BranchDueReport_GroupsStudentsByProgram()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var other = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var s1 = await NewStudentAsync(c, b, p, [c1]);
        var s2 = await NewStudentAsync(c, b, p, [c1]);
        await NewStudentAsync(c, other, p, [c1]);   // must not appear in this branch's report

        await PayAsync(c, s1, b, 400);

        var report = await c.GetFromJsonAsync<BranchDueResp>($"/branches/{b}/dues");
        Assert.NotNull(report);
        Assert.Equal(1600, report.TotalDue);         // (1000-400) + 1000
        var row = Assert.Single(report.ByProgram);
        Assert.Equal(2, row.Enrollments);
        Assert.Equal(1600, row.Due);
    }

    [Fact]
    public async Task SameMobileKeepsPerEnrollmentNameSnapshots()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var mobile = "019" + Random.Shared.Next(10000000, 99999999);

        async Task<EnrollResp> Admit(string name)
        {
            var r = await c.PostAsJsonAsync("/students", new
            {
                studentName = name,
                mobile,
                branchId = b,
                programId = p,
                courseIds = new[] { c1 },
                discountPercent = 0
            });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            return (await r.Content.ReadFromJsonAsync<EnrollResp>())!;
        }

        var first = await Admit("First Name");
        var pay = await PayAsync(c, first.Id, b, 100);
        var second = await Admit("Second Name");
        Assert.Equal("First Name", first.StudentName);
        Assert.Equal("Second Name", second.StudentName);

        // The earlier admission is never rewritten, and the master row is not
        // overwritten either (siblings can share a mobile).
        var firstAgain = await c.GetFromJsonAsync<Envelope>($"/students/{first.Id}");
        Assert.Equal("First Name", firstAgain!.Enrollment.StudentName);

        // An old receipt must reprint the name it was issued with.
        var receipt = await c.GetFromJsonAsync<ReceiptResp>($"/receipts/{pay.ReceiptNo}");
        Assert.Equal("First Name", receipt!.StudentName);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        Assert.Equal(1, await db.Students.CountAsync(s => s.Mobile == mobile));
        var studentRow = await db.Students.SingleAsync(s => s.Mobile == mobile);
        Assert.Equal("First Name", studentRow.Name);
        Assert.Equal(2, await db.Enrollments.CountAsync(e => e.StudentId == studentRow.Id));
    }

    [Fact]
    public async Task StudentListPaging_SlicesAndReportsTotal()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        for (var i = 0; i < 5; i++)
        {
            var r = await c.PostAsJsonAsync("/students", new
            {
                studentName = $"Paged {i}",
                mobile = $"018{DateTime.UtcNow.Ticks % 10000000}{i}",
                branchId = b,
                programId = p,
                courseIds = new[] { c1 },
                discountPercent = 0
            });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }

        var page2 = await c.GetAsync("/students?page=2&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page2.StatusCode);
        Assert.Equal("5", page2.Headers.GetValues("X-Total-Count").Single());
        Assert.Equal(2, (await page2.Content.ReadFromJsonAsync<List<StudentSummary>>())!.Count);

        // No paging params keeps the brief's "all students" behavior.
        var all = await c.GetAsync("/students");
        Assert.Equal("5", all.Headers.GetValues("X-Total-Count").Single());
        Assert.Equal(5, (await all.Content.ReadFromJsonAsync<List<StudentSummary>>())!.Count);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/students?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/students?pageSize=1000")).StatusCode);
    }

    [Fact]
    public async Task ProgramListPaging_SlicesAndReportsTotal()
    {
        using var c = Client();
        for (var i = 0; i < 3; i++)
        {
            var r = await c.PostAsJsonAsync("/programs", new
            {
                name = $"Paged Program {Guid.NewGuid():N}",
                courses = new[] { new { name = "Course", feeAmount = 100 } }
            });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }
        var page2 = await c.GetAsync("/programs?page=2&pageSize=2");
        Assert.Equal("3", page2.Headers.GetValues("X-Total-Count").Single());
        Assert.Single((await page2.Content.ReadFromJsonAsync<List<ProgramResp>>())!);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/programs?page=1")).StatusCode);
    }

    [Fact]
    public async Task StudentDetailPaymentsPaging_KeepsPaidTotal()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        for (var i = 0; i < 3; i++) await PayAsync(c, sid, b, 100);

        var r = await c.GetAsync($"/students/{sid}?paymentsPage=2&paymentsPageSize=2");
        Assert.Equal("3", r.Headers.GetValues("X-Payments-Total-Count").Single());
        var d = (await r.Content.ReadFromJsonAsync<Envelope>())!;
        Assert.Single(d.Payments);
        // Paid is over ALL payments, not just the visible page.
        Assert.Equal(300, d.Enrollment.TotalPaid);
        Assert.Equal(700, d.Enrollment.Due);
    }

    [Fact]
    public async Task CollectionPaging_KeepsDayTotals()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        for (var i = 0; i < 3; i++) await PayAsync(c, sid, b, 100);

        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).ToString("yyyy-MM-dd");
        var r = await c.GetAsync($"/branches/{b}/collections?date={day}&paymentsPage=2&paymentsPageSize=2");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var d = (await r.Content.ReadFromJsonAsync<CollectionResp>())!;
        Assert.Single(d.Payments);
        Assert.Equal(300, d.TotalCollected);   // whole day, not the page
        Assert.Equal(3, d.PaymentTotal);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.GetAsync($"/branches/{b}/collections?date={day}&paymentsPage=1")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentAdmissionsOfSameMobile_CreateOneStudentOnly()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var mobile = "017" + Random.Shared.Next(10000000, 99999999);

        var clients = Enumerable.Range(0, 10).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select((x, i) =>
            x.PostAsJsonAsync("/students", new
            {
                studentName = "Racer " + i,
                mobile,
                branchId = b,
                programId = p,
                courseIds = new[] { c1 },
                discountPercent = 0
            })));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        Assert.Equal(1, await db.Students.CountAsync(s => s.Mobile == mobile));
        var studentId = await db.Students.Where(s => s.Mobile == mobile).Select(s => s.Id).SingleAsync();
        Assert.Equal(10, await db.Enrollments.CountAsync(e => e.StudentId == studentId));
    }

    [Fact]
    public async Task ProgramWithNullCourseElement_Returns400()
    {
        using var c = Client();
        var body = "{\"name\":\"NullElem " + Guid.NewGuid().ToString("N")[..8] + "\",\"courses\":[null]}";
        var r = await c.PostAsync("/programs", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task CollectionForExtremeDates_DoesNotCrash()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        foreach (var date in new[] { "0001-01-01", "9999-12-31" })
        {
            var r = await c.GetAsync($"/branches/{b}/collections?date={date}");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }
    }

    [Fact]
    public async Task PaymentAcceptsBranchIdInTheBody()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        // No X-Branch-Id header this time.
        var r = await c.PostAsJsonAsync($"/students/{sid}/payments", new { amount = 100, branchId = b });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(b, (await r.Content.ReadFromJsonAsync<PaymentResp>())!.BranchId);
    }

    [Fact]
    public async Task PaymentWithoutAnyBranch_UsesTheEnrollmentBranch()
    {
        using var c = Client();
        var code = NextCode();
        var br = await c.PostAsJsonAsync("/branches", new { code, name = "Fallback Branch" });
        Assert.Equal(HttpStatusCode.Created, br.StatusCode);
        var b = (await br.Content.ReadFromJsonAsync<BranchResp>())!.Id;
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        // Neither header nor body branch: attributed to the enrollment branch.
        var r = await c.PostAsJsonAsync($"/students/{sid}/payments", new { amount = 100 });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var pay = (await r.Content.ReadFromJsonAsync<PaymentResp>())!;
        Assert.Equal(b, pay.BranchId);
        Assert.StartsWith(code, pay.ReceiptNo);
    }

    [Fact]
    public async Task EnrollmentCreateResponse_IncludesBranchName()
    {
        using var c = Client();
        var br = await c.PostAsJsonAsync("/branches", new { code = NextCode(), name = "Named Branch" });
        var b = (await br.Content.ReadFromJsonAsync<BranchResp>())!.Id;
        var (p, c1, _) = await NewProgramAsync(c);

        var r = await c.PostAsJsonAsync("/students", new
        {
            studentName = "Branch Name Check",
            mobile = "017" + Random.Shared.Next(10000000, 99999999),
            branchId = b,
            programId = p,
            courseIds = new[] { c1 },
            discountPercent = 0
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("Named Branch", (await r.Content.ReadFromJsonAsync<EnrollResp>())!.BranchName);
    }

    [Fact]
    public async Task ConcurrentAdmissionsWithSameMobile_EachCreatesAnEnrollment()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var mobile = "017" + Random.Shared.Next(10000000, 99999999);

        var clients = Enumerable.Range(0, 6).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select(x => x.PostAsJsonAsync("/students", new
        {
            studentName = "Same Mobile",
            mobile,
            branchId = b,
            programId = p,
            courseIds = new[] { c1 },
            discountPercent = 0
        })));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var ids = new List<string>();
        foreach (var r in results) ids.Add((await r.Content.ReadFromJsonAsync<EnrollResp>())!.Id);
        Assert.Equal(6, ids.Distinct().Count());

        var list = await c.GetFromJsonAsync<List<StudentSummary>>($"/students?search={mobile}");
        Assert.Equal(6, list!.Count);
    }

    [Fact]
    public async Task BriefSilentShortInputsAndExtremeCourseFees_AreAccepted()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);

        // Zero fee and a fee above the old invented 100M cap are both legitimate input.
        var pr = await c.PostAsJsonAsync("/programs", new
        {
            name = "Extreme Fees " + Guid.NewGuid().ToString("N")[..8],
            courses = new[]
            {
                new { name = "Free", feeAmount = 0 },
                new { name = "Pricey", feeAmount = 200_000_000 }
            }
        });
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var prog = (await pr.Content.ReadFromJsonAsync<ProgramResp>())!;

        // One-character name and a short mobile: the brief sets no minimum lengths.
        var r = await c.PostAsJsonAsync("/students", new
        {
            studentName = "A",
            mobile = "123",
            branchId = b,
            programId = prog.Id,
            courseIds = prog.Courses.Select(x => x.Id).ToArray(),
            discountPercent = 0
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var enrolled = (await r.Content.ReadFromJsonAsync<EnrollResp>())!;
        Assert.Equal(200_000_000, enrolled.TotalPayable);
    }

    [Fact]
    public async Task PaymentAboveTheOldCapReturns422()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{sid}/payments")
        { Content = JsonContent.Create(new { amount = 100_000_001 }) };
        req.Headers.Add("X-Branch-Id", b);
        var r = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task DuplicateCourseNamesInOneProgram_RejectedAs400()
    {
        using var c = Client();
        var r = await c.PostAsJsonAsync("/programs", new
        {
            name = "Dup " + Guid.NewGuid().ToString("N")[..8],
            courses = new[] { new { name = "Same", feeAmount = 100 }, new { name = "same", feeAmount = 200 } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ConcurrentDuplicateBranchCodes_NeverReturn500()
    {
        using var c = Client();
        var code = NextCode();
        var clients = Enumerable.Range(0, 12).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select(x =>
            x.PostAsJsonAsync("/branches", new { code, name = "Race " + Guid.NewGuid().ToString("N")[..6] })));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(results, r => Assert.True(
            r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            "unexpected " + r.StatusCode));
    }

    [Fact]
    public async Task ConcurrentDuplicateProgramNames_NeverReturn500()
    {
        using var c = Client();
        var name = "Race Program " + Guid.NewGuid().ToString("N")[..8];
        var clients = Enumerable.Range(0, 12).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select(x =>
            x.PostAsJsonAsync("/programs", new { name, courses = new[] { new { name = "Only", feeAmount = 100 } } })));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(results, r => Assert.True(
            r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            "unexpected " + r.StatusCode));
    }

    [Fact]
    public async Task ReversedReceiptNumber_IsNeverReused()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        var first = await PayAsync(c, sid, b, 300);
        var rev = await c.PostAsJsonAsync($"/payments/{first.Id}/reversal", new { reason = "Mistake" });
        Assert.Equal(HttpStatusCode.Created, rev.StatusCode);

        var second = await PayAsync(c, sid, b, 300);
        Assert.NotEqual(first.ReceiptNo, second.ReceiptNo);
        Assert.Equal(long.Parse(first.ReceiptNo[2..]) + 1, long.Parse(second.ReceiptNo[2..]));
    }

    [Fact]
    public async Task StudentSearch_TreatsLikeWildcardsLiterally()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        async Task Admit(string name)
        {
            var r = await c.PostAsJsonAsync("/students", new
            {
                studentName = name,
                mobile = "017" + Random.Shared.Next(10000000, 99999999),
                branchId = b,
                programId = p,
                courseIds = new[] { c1 },
                discountPercent = 0
            });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }

        await Admit("Under_score Literal");
        await Admit("UnderXscore Other");
        var underscore = await c.GetFromJsonAsync<List<StudentSummary>>("/students?search=Under_");
        Assert.Contains(underscore!, s => s.StudentName == "Under_score Literal");
        Assert.DoesNotContain(underscore!, s => s.StudentName == "UnderXscore Other");

        await Admit("Percent 100% Literal");
        await Admit("Percent 100X Other");
        var percent = await c.GetFromJsonAsync<List<StudentSummary>>("/students?search=100%25");
        Assert.Contains(percent!, s => s.StudentName == "Percent 100% Literal");
        Assert.DoesNotContain(percent!, s => s.StudentName == "Percent 100X Other");
    }

    [Fact]
    public async Task StudentSearch_TrigramIndexesExist()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT indexdef FROM pg_indexes WHERE tablename = 'Enrollments' AND indexdef LIKE '%gin_trgm_ops%';";
        var defs = new List<string>();
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) defs.Add(r.GetString(0));
        Assert.Equal(2, defs.Count);
    }

    [Fact]
    public async Task HugePageNumbers_ReturnEmptyPagesNot500()
    {
        // (page-1)*pageSize overflows int32 at these values; the result must be
        // an empty page with the real total, never a 500.
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        await PayAsync(c, sid, b, 100);
        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).ToString("yyyy-MM-dd");

        var students = await c.GetAsync("/students?page=99999999&pageSize=200");
        Assert.Equal(HttpStatusCode.OK, students.StatusCode);
        Assert.Empty((await students.Content.ReadFromJsonAsync<List<StudentSummary>>())!);

        var programs = await c.GetAsync("/programs?page=2147483647&pageSize=200");
        Assert.Equal(HttpStatusCode.OK, programs.StatusCode);
        Assert.Empty((await programs.Content.ReadFromJsonAsync<List<ProgramResp>>())!);

        var detail = await c.GetAsync($"/students/{sid}?paymentsPage=99999999&paymentsPageSize=200");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Empty((await detail.Content.ReadFromJsonAsync<Envelope>())!.Payments);

        var collection = await c.GetAsync($"/branches/{b}/collections?date={day}&paymentsPage=99999999&paymentsPageSize=200&reversalsPage=99999999&reversalsPageSize=200");
        Assert.Equal(HttpStatusCode.OK, collection.StatusCode);
        var report = await collection.Content.ReadFromJsonAsync<CollectionResp>();
        Assert.Empty(report!.Payments);
        Assert.Equal(100, report.TotalCollected);   // totals are page-independent
    }

    [Fact]
    public async Task QuotedJsonNumbers_AreRejected()
    {
        // Strict number handling: money/percent fields must be JSON numbers,
        // not strings the web defaults used to coerce silently.
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        async Task<HttpStatusCode> RawPost(string path, string json, string? branch = null)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (branch is not null) req.Headers.Add("X-Branch-Id", branch);
            return (await c.SendAsync(req)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await RawPost($"/students/{sid}/payments", "{\"amount\":\"100\"}", b));
        Assert.Equal(HttpStatusCode.BadRequest, await RawPost("/programs", "{\"name\":\"Quoted Fee\",\"courses\":[{\"name\":\"C\",\"feeAmount\":\"100\"}]}"));
        Assert.Equal(HttpStatusCode.BadRequest, await RawPost("/students",
            $"{{\"studentName\":\"Q\",\"mobile\":\"01700000001\",\"branchId\":\"{b}\",\"programId\":\"{p}\",\"courseIds\":[\"{c1}\"],\"discountPercent\":\"10\"}}"));
    }

    [Fact]
    public async Task OversizedRequestId_IsReplacedNotEchoed()
    {
        using var c = Client();
        var huge = new string('x', 5000);
        var req = new HttpRequestMessage(HttpMethod.Get, "/health");
        req.Headers.Add("X-Request-Id", huge);
        var r = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var echoed = r.Headers.GetValues("X-Request-Id").Single();
        Assert.NotEqual(huge, echoed);
        Assert.True(echoed.Length <= 64);
    }

    // ── idempotency, receipts, health ──
    async Task<HttpResponseMessage> PayRawAsync(HttpClient c, string studentId, string branchId, long amount, string? key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/students/{studentId}/payments")
        { Content = JsonContent.Create(new { amount }) };
        req.Headers.Add("X-Branch-Id", branchId);
        if (key is not null) req.Headers.Add("Idempotency-Key", key);
        return await c.SendAsync(req);
    }

    [Fact]
    public async Task IdempotentPayment_SameKeyReturnsTheOriginalPayment()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var key = Guid.NewGuid().ToString("N");

        var first = await PayRawAsync(c, sid, b, 100, key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = (await first.Content.ReadFromJsonAsync<PaymentResp>())!;

        var retry = await PayRawAsync(c, sid, b, 100, key);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);          // replay, not a new 201
        var retryBody = (await retry.Content.ReadFromJsonAsync<PaymentResp>())!;
        Assert.Equal(firstBody.Id, retryBody.Id);
        Assert.Equal(firstBody.ReceiptNo, retryBody.ReceiptNo);

        var detail = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Single(detail!.Payments);

        // a different key is a new operation
        var other = await PayRawAsync(c, sid, b, 100, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task IdempotencyKeyReusedForAnotherStudent_IsRejected()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var s1 = await NewStudentAsync(c, b, p, [c1]);
        var s2 = await NewStudentAsync(c, b, p, [c1]);
        var key = Guid.NewGuid().ToString("N");

        Assert.Equal(HttpStatusCode.Created, (await PayRawAsync(c, s1, b, 100, key)).StatusCode);
        var reuse = await PayRawAsync(c, s2, b, 100, key);
        Assert.Equal(HttpStatusCode.Conflict, reuse.StatusCode);
    }

    [Fact]
    public async Task ConcurrentSameIdempotencyKey_CreatesExactlyOnePayment()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var key = Guid.NewGuid().ToString("N");

        var clients = Enumerable.Range(0, 10).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select(x => PayRawAsync(x, sid, b, 100, key)));

        Assert.All(results, r => Assert.True(
            r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, "unexpected " + r.StatusCode));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        var receipts = new List<string>();
        foreach (var r in results) receipts.Add((await r.Content.ReadFromJsonAsync<PaymentResp>())!.ReceiptNo);
        Assert.Single(receipts.Distinct());
        var detail = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Single(detail!.Payments);
    }

    [Fact]
    public async Task ConcurrentSameKeyForDifferentStudents_OnlyOneWins()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var students = new List<string>();
        for (var i = 0; i < 6; i++) students.Add(await NewStudentAsync(c, b, p, [c1]));
        var key = Guid.NewGuid().ToString("N");

        var clients = Enumerable.Range(0, students.Count).Select(_ => Client()).ToArray();
        var results = await Task.WhenAll(clients.Select((x, i) => PayRawAsync(x, students[i], b, 100, key)));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(results, r => Assert.True(
            r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            "unexpected " + r.StatusCode));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        Assert.Equal(1, await db.Payments.CountAsync(x => x.IdempotencyKey == key));
    }

    [Fact]
    public async Task ReceiptReprint_ReturnsAllDetails_And404ForUnknown()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var pay = await PayAsync(c, sid, b, 250);

        var receipt = await c.GetFromJsonAsync<ReceiptResp>($"/receipts/{pay.ReceiptNo}");
        Assert.NotNull(receipt);
        Assert.Equal(pay.ReceiptNo, receipt.ReceiptNo);
        Assert.Equal(250, receipt.Amount);
        Assert.Equal(sid, receipt.EnrollmentId);
        Assert.False(receipt.IsReversed);
        Assert.False(string.IsNullOrWhiteSpace(receipt.StudentName));
        Assert.False(string.IsNullOrWhiteSpace(receipt.BranchName));

        var missing = await c.GetAsync("/receipts/9999999999");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Health_ReportsDatabaseUp()
    {
        using var c = Client();
        var health = await c.GetFromJsonAsync<HealthResp>("/health");
        Assert.NotNull(health);
        Assert.Equal("up", health.Database);
        // Redis is optional in tests (no server); it must be reported, not crash.
        Assert.False(string.IsNullOrWhiteSpace(health.Redis));

        // Readiness must be 200 while the database is reachable.
        var ready = await c.GetFromJsonAsync<HealthResp>("/health/ready");
        Assert.NotNull(ready);
        Assert.Equal("ready", ready.Status);
        Assert.Equal("up", ready.Database);
    }

    [Fact]
    public async Task ConcurrentPaymentsAndReversals_StudentDetailStaysConsistent()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);   // payable 1000
        var pays = new List<PaymentResp>();
        for (var i = 0; i < 5; i++) pays.Add(await PayAsync(c, sid, b, 100));

        var writerTasks = pays.Select(x =>
            c.PostAsJsonAsync($"/payments/{x.Id}/reversal", new { reason = "Consistency test" })).ToArray();
        var readTasks = Enumerable.Range(0, 20).Select(async _ =>
        {
            var d = await c.GetFromJsonAsync<Envelope>($"/students/{sid}?paymentsPage=1&paymentsPageSize=10");
            Assert.NotNull(d);
            // All payments fit one page: within one snapshot the non-reversed sum
            // must equal the reported paid total.
            Assert.Equal(d!.Enrollment.TotalPaid, d.Payments.Where(x => !x.IsReversed).Sum(x => x.Amount));
        }).ToArray();

        await Task.WhenAll(readTasks);
        var writes = await Task.WhenAll(writerTasks);
        Assert.All(writes, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        var final = await c.GetFromJsonAsync<Envelope>($"/students/{sid}");
        Assert.Equal(0, final!.Enrollment.TotalPaid);
        Assert.Equal(1000, final.Enrollment.Due);
    }

    [Fact]
    public async Task BranchDueReport_CountsSiblingsSharingAMobileAsTwoAdmissions()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var mobile = "019" + Random.Shared.Next(10000000, 99999999);

        foreach (var name in new[] { "Sibling One", "Sibling Two" })
        {
            var r = await c.PostAsJsonAsync("/students", new
            {
                studentName = name,
                mobile,
                branchId = b,
                programId = p,
                courseIds = new[] { c1 },
                discountPercent = 0
            });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }

        var report = await c.GetFromJsonAsync<BranchDueResp>($"/branches/{b}/dues");
        var row = Assert.Single(report!.ByProgram);
        Assert.Equal(2, row.Enrollments);   // two admissions, even though the mobile is shared
        Assert.Equal(2000, row.Due);
    }

    [Fact]
    public async Task ReversalListIsPagedWithThePayments()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);   // payable 1000
        var pays = new List<PaymentResp>();
        for (var i = 0; i < 14; i++) pays.Add(await PayAsync(c, sid, b, 50));
        foreach (var pay in pays)
            Assert.Equal(HttpStatusCode.Created,
                (await c.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Paging test" })).StatusCode);

        async Task<(int Rows, List<string> PaymentIds, List<string> ReversalIds, long Paid)> Page(int page)
        {
            var r = await c.GetAsync($"/students/{sid}?paymentsPage={page}&paymentsPageSize=10");
            Assert.Equal("14", r.Headers.GetValues("X-Payments-Total-Count").Single());
            var d = (await r.Content.ReadFromJsonAsync<Envelope>())!;
            Assert.All(d.Payments, x => Assert.True(x.IsReversed));
            return (d.Payments.Count, d.Payments.Select(x => x.Id).OrderBy(x => x).ToList(),
                d.Reversals.Select(x => x.PaymentId).OrderBy(x => x).ToList(), d.Enrollment.TotalPaid);
        }

        var first = await Page(1);
        var second = await Page(2);
        Assert.Equal(10, first.Rows);
        Assert.Equal(4, second.Rows);
        Assert.Equal(first.PaymentIds, first.ReversalIds);   // reversals only for this page
        Assert.Equal(second.PaymentIds, second.ReversalIds);
        Assert.Equal(0, first.Paid);
        Assert.Equal(0, second.Paid);
    }

    [Fact]
    public async Task VersionedCache_RaceCannotRepopulateStaleValue()
    {
        var redis = Environment.GetEnvironmentVariable("REDIS_URL");
        if (string.IsNullOrWhiteSpace(redis)) return;   // only runs where Redis is provided
        var options = ConfigurationOptions.Parse(redis);
        // Refuse to touch the default database: require an explicitly isolated one.
        if (options.DefaultDatabase is null or 0) return;

        using var conn = await ConnectionMultiplexer.ConnectAsync(options);
        var server = conn.GetServer(conn.GetEndPoints()[0]);
        var redisDb = conn.GetDatabase();
        // Delete only this app's cache keys, never FLUSHDB on a possibly shared server.
        foreach (var pattern in new[] { "ledger:branches:*", "ledger:programs:*" })
            await foreach (var key in server.KeysAsync(database: options.DefaultDatabase.Value, pattern: pattern))
                await redisDb.KeyDeleteAsync(key);

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Redis:ConnectionString"] = redis }).Build();
        var reader = new CacheService(config, NullLogger<CacheService>.Instance);
        var writer = new CacheService(config, NullLogger<CacheService>.Instance);

        var (v1, miss) = await reader.GetBranchesAsync();   // reader misses and goes to the DB
        Assert.Null(miss);

        await writer.InvalidateSetupAsync();                // an update bumps the version meanwhile
        await reader.SetBranchesAsync(v1, [new BranchResponse("b1", "01", "Old")]);

        var (v2, stale) = await writer.GetBranchesAsync();
        Assert.NotEqual(v1, v2);
        Assert.Null(stale);                                // the old value is never published

        await writer.SetBranchesAsync(v2, [new BranchResponse("b2", "02", "New")]);
        var (_, fresh) = await reader.GetBranchesAsync();
        Assert.Equal("New", fresh!.Single().Name);
    }

    [Fact]
    public async Task CacheDegradesWhenRedisIsUnavailable()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Redis:ConnectionString"] = "localhost:1" }).Build();
        var cache = new CacheService(config, NullLogger<CacheService>.Instance);

        await cache.InvalidateSetupAsync();              // must not throw
        await cache.SetBranchesAsync("0", []);           // must not throw
        var (_, value) = await cache.GetBranchesAsync();
        Assert.Null(value);
    }

    /// <summary>A LedgerService whose DbContext pauses on one chosen SQL command.</summary>
    (LedgerService Service, LedgerDbContext Db, PauseOnCommand Pause) ControlledService()
    {
        var pause = new PauseOnCommand();
        var options = new DbContextOptionsBuilder<LedgerDbContext>()
            .UseNpgsql(_connectionString).AddInterceptors(pause).Options;
        var db = new LedgerDbContext(options);
        var hub = new Mock<IHubContext<LedgerHub>>().Object;
        var service = new LedgerService(
            new SetupService(db, new Mock<ICacheService>().Object),
            new EnrollmentService(db, hub, NullLogger<EnrollmentService>.Instance),
            new PaymentService(db, hub, NullLogger<PaymentService>.Instance),
            new ReportService(db));
        return (service, db, pause);
    }

    [Fact]
    public async Task CollectionReport_IsSnapshotConsistent_AtAControlledInterleaving()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        for (var i = 0; i < 5; i++) await PayAsync(c, sid, b, 100);
        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).ToString("yyyy-MM-dd");

        var (service, db, pause) = ControlledService();
        await using var _ = db;
        // Pause just before the payment rows, after the totals and count ran.
        pause.Match = "ORDER BY p.\"ReceivedAt\"";
        var reportTask = service.GetCollectionAsync(b, day, 1, 200, 1, 200);
        CollectionResponse report;
        try
        {
            await pause.Hit.Task.WaitAsync(TimeSpan.FromSeconds(20));
            var pay = await PayAsync(c, sid, b, 100);   // commits while the report is paused
            pause.Release.TrySetResult();
            report = await reportTask;

            // Rows, counts and totals must all be from the pre-payment snapshot.
            Assert.Equal(report.TotalCollected, report.Payments.Sum(x => x.Amount));
            Assert.Equal(report.PaymentTotal, report.Payments.Count);
            Assert.DoesNotContain(report.Payments, x => x.ReceiptNo == pay.ReceiptNo);

            // And a fresh read must now see the payment.
            var fresh = await service.GetCollectionAsync(b, day, 1, 200, 1, 200);
            Assert.Contains(fresh.Payments, x => x.ReceiptNo == pay.ReceiptNo);
            Assert.Equal(report.TotalCollected + 100, fresh.TotalCollected);
            Assert.Equal(report.PaymentTotal + 1, fresh.PaymentTotal);
        }
        finally
        {
            pause.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task StudentDetail_IsSnapshotConsistent_AtAControlledInterleaving()
    {
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var pay = await PayAsync(c, sid, b, 100);

        var (service, db, pause) = ControlledService();
        await using var _ = db;
        // Pause just before the payment page, after the paid total ran.
        pause.Match = "ORDER BY p.\"ReceivedAt\" DESC";
        var detailTask = service.GetStudentAsync(sid, 1, 10);
        try
        {
            await pause.Hit.Task.WaitAsync(TimeSpan.FromSeconds(20));
            var rev = await c.PostAsJsonAsync($"/payments/{pay.Id}/reversal", new { reason = "Controlled interleaving" });
            Assert.Equal(HttpStatusCode.Created, rev.StatusCode);

            pause.Release.TrySetResult();
            var (detail, _) = await detailTask;

            // The page and its reversal flags must match the paid total's snapshot.
            Assert.Equal(detail.Enrollment.TotalPaid, detail.Payments.Where(x => !x.IsReversed).Sum(x => x.Amount));
            Assert.All(detail.Payments, x => Assert.False(x.IsReversed));

            // A fresh read now sees the reversal and the reduced paid total.
            var (fresh, _) = await service.GetStudentAsync(sid, 1, 10);
            Assert.All(fresh.Payments, x => Assert.True(x.IsReversed));
            Assert.Equal(0, fresh.Enrollment.TotalPaid);
            Assert.Equal(1000, fresh.Enrollment.Due);
        }
        finally
        {
            pause.Release.TrySetResult();
        }
    }

    static string? RabbitUrl => Environment.GetEnvironmentVariable("RABBITMQ_URL");

    static async Task WaitForAsync(Func<Task<bool>> condition, int seconds = 25)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(200);
        }
        Assert.Fail("condition was not met in time");
    }

    async Task<(string EventId, string Payload)> PayAndGetEventAsync(HttpClient c, string branchId, string studentId)
    {
        var pay = await PayAsync(c, studentId, branchId, 100);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var row = await db.Outbox.AsNoTracking()
            .FirstAsync(o => o.Type == "PaymentReceived" && o.CorrelationId == pay.Id);
        return (row.Id, row.Payload);
    }

    [Fact]
    public async Task PaymentEventIsPublishedAndConsumedOnce()
    {
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;   // only runs where RabbitMQ is provided
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var (eventId, _) = await PayAndGetEventAsync(c, b, sid);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await WaitForAsync(async () => await db.Inbox.AnyAsync(x => x.Id == eventId && x.Consumer == "notifications"));

        Assert.True(await db.Outbox.Where(o => o.Id == eventId).Select(o => o.Published).SingleAsync());
        Assert.Equal(1, await db.Inbox.CountAsync(x => x.Id == eventId));
        var notification = await db.Notifications.SingleAsync(n => n.EventId == eventId);
        Assert.Contains("Payment of TK 100 received", notification.Message);
    }

    [Fact]
    public async Task DuplicateDeliveryIsIgnored()
    {
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var (eventId, payload) = await PayAndGetEventAsync(c, b, sid);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await WaitForAsync(async () => await db.Inbox.AnyAsync(x => x.Id == eventId));

        // Deliver the very same event again.
        var factory = new ConnectionFactory { Uri = new Uri(RabbitUrl!) };
        using var conn = await factory.CreateConnectionAsync();
        await using var ch = await conn.CreateChannelAsync();
        var props = new BasicProperties
        {
            MessageId = eventId,
            Type = "PaymentReceived",
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
        };
        await ch.BasicPublishAsync("ledger.events", "payment.recorded", mandatory: true, props, Encoding.UTF8.GetBytes(payload));
        await Task.Delay(2000);

        Assert.Equal(1, await db.Inbox.CountAsync(x => x.Id == eventId));
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.EventId == eventId));
    }

    [Fact]
    public async Task PoisonMessageGoesToTheDeadQueue()
    {
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;
        var id = "poison-" + Guid.NewGuid().ToString("N");
        var factory = new ConnectionFactory { Uri = new Uri(RabbitUrl!) };
        using var conn = await factory.CreateConnectionAsync();
        await using var ch = await conn.CreateChannelAsync();
        var props = new BasicProperties
        {
            MessageId = id,
            Type = "PaymentReceived",
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
        };
        await ch.BasicPublishAsync("ledger.events", "payment.recorded", mandatory: true, props, Encoding.UTF8.GetBytes("not json"));

        var deadline = DateTime.UtcNow.AddSeconds(25);
        var found = false;
        while (DateTime.UtcNow < deadline && !found)
        {
            var got = await ch.BasicGetAsync("ledger.notifications.dead", autoAck: true);
            if (got is null) { await Task.Delay(300); continue; }
            if (got.BasicProperties.MessageId == id) found = true;
        }
        Assert.True(found, "poison message did not reach the dead queue");
    }

    [Fact]
    public async Task ConfirmedPublish_ThrowsWhenUnroutableOrChannelClosed()
    {
        // The consumer acks the original only after this helper returns; these
        // two failure modes must therefore surface as exceptions, never success.
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;
        var factory = new ConnectionFactory { Uri = new Uri(RabbitUrl!) };
        using var conn = await factory.CreateConnectionAsync();
        var opts = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var ch = await conn.CreateChannelAsync(opts);
        using var gate = new SemaphoreSlim(1, 1);
        var log = NullLogger<OutboxPublisher>.Instance;
        BasicProperties Props(string id) => new()
        {
            MessageId = id,
            Type = "PaymentReceived",
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
        };
        var body = Encoding.UTF8.GetBytes("{}");

        // Unroutable mandatory publish: returned by the broker, never confirmed.
        await Assert.ThrowsAnyAsync<Exception>(() => ConfirmedPublish.PublishConfirmedAsync(
            ch, gate, "ledger.retry", "no.such.key", Props("conf-unroutable-" + Guid.NewGuid().ToString("N")[..8]), body, log));

        // Closed channel: publish cannot even be attempted.
        var ch2 = await conn.CreateChannelAsync(opts);
        await ch2.CloseAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => ConfirmedPublish.PublishConfirmedAsync(
            ch2, gate, "ledger.retry", "notification.retry", Props("conf-closed-" + Guid.NewGuid().ToString("N")[..8]), body, log));

        // Happy path on the same confirm channel still works afterwards, and
        // the message is cleansable from the retry queue.
        var okId = "conf-ok-" + Guid.NewGuid().ToString("N")[..8];
        await ConfirmedPublish.PublishConfirmedAsync(
            ch, gate, "ledger.retry", "notification.retry", Props(okId), body, log);
        var got = await ch.BasicGetAsync("ledger.notifications.retry", autoAck: true);
        Assert.NotNull(got);
        Assert.Equal(okId, got!.BasicProperties.MessageId);
    }

    [Fact]
    public async Task OutboxDeadLetter_ListAndReplay_PreservesIdAndDedupes()
    {
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);
        var (eventId, _) = await PayAndGetEventAsync(c, b, sid);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await WaitForAsync(async () => await db.Inbox.AnyAsync(x => x.Id == eventId));

        // Force the (already delivered) event into terminal state, as if its
        // publishes had exhausted attempts before ever being confirmed.
        var row = await db.Outbox.SingleAsync(o => o.Id == eventId);
        row.Published = false; row.PublishedAt = null; row.Attempts = 5;
        row.LastError = "simulated terminal failure"; row.DeadLetteredAt = DateTime.UtcNow; row.LeaseUntil = null;
        await db.SaveChangesAsync();

        var dead = await c.GetFromJsonAsync<List<OutboxDeadLetterResponse>>("/ops/outbox/dead-letters");
        var mine = Assert.Single(dead!, d => d.Id == eventId);
        Assert.Equal(5, mine.Attempts);
        Assert.Equal("simulated terminal failure", mine.LastError);

        Assert.Equal(HttpStatusCode.NotFound,
            (await c.PostAsync("/ops/outbox/nope/replay", null)).StatusCode);

        var (eventId2, _) = await PayAndGetEventAsync(c, b, sid);
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PostAsync($"/ops/outbox/{eventId2}/replay", null)).StatusCode);

        var replay = await c.PostAsync($"/ops/outbox/{eventId}/replay", null);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayed = await replay.Content.ReadFromJsonAsync<OutboxDeadLetterResponse>();
        Assert.Equal(eventId, replayed!.Id);          // original id preserved
        Assert.Equal(0, replayed.Attempts);
        Assert.Equal(1, replayed.ReplayCount);        // audit trail recorded
        Assert.NotNull(replayed.LastReplayedAt);

        // The publisher picks it up again; the consumer inbox dedupe (same
        // MessageId) must prevent a second notification projection.
        await WaitForAsync(async () => await db.Outbox.Where(o => o.Id == eventId).Select(o => o.Published).SingleAsync());
        await Task.Delay(1500);
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.EventId == eventId));
    }

    [Fact]
    public async Task OutboxRecording_StalePublisherCannotOverwriteWinner()
    {
        // Simulates lease expiry + reclaim: publisher A stalls mid-publish,
        // publisher B reclaims, publishes and records success; A's late
        // failure must not un-publish the row or bump its attempts.
        using var c = Client();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var id = "o_stale_" + Guid.NewGuid().ToString("N")[..8];
        db.Outbox.Add(new OutboxEvent
        {
            Id = id,
            Type = "Test",
            Payload = "{}",
            Published = false,
            Attempts = 0,
            LeaseUntil = DateTime.UtcNow.AddMinutes(10),   // claimed by "B": background publisher skips
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        Assert.True(await OutboxPublisher.RecordPublishedAsync(db, id));
        var (attempts, dead) = await OutboxPublisher.RecordFailureAsync(db, id, "late failure from stale publisher");
        Assert.Equal(-1, attempts);
        Assert.False(dead);

        var row = await db.Outbox.AsNoTracking().SingleAsync(o => o.Id == id);
        Assert.True(row.Published);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LastError);

        // Failure recording is monotonic against live state, dead-letters once.
        var id2 = "o_fail_" + Guid.NewGuid().ToString("N")[..8];
        db.Outbox.Add(new OutboxEvent
        {
            Id = id2,
            Type = "Test",
            Payload = "{}",
            Published = false,
            Attempts = 0,
            LeaseUntil = DateTime.UtcNow.AddMinutes(10),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        for (var i = 1; i <= 4; i++)
        {
            var (a, d) = await OutboxPublisher.RecordFailureAsync(db, id2, "boom");
            Assert.Equal(i, a); Assert.False(d);
        }
        var (a5, d5) = await OutboxPublisher.RecordFailureAsync(db, id2, "boom");
        Assert.Equal(5, a5); Assert.True(d5);
        var (a6, d6) = await OutboxPublisher.RecordFailureAsync(db, id2, "boom again");
        Assert.Equal(6, a6); Assert.False(d6);   // transition counted exactly once
        Assert.NotNull((await db.Outbox.AsNoTracking().SingleAsync(o => o.Id == id2)).DeadLetteredAt);
    }

    [Fact]
    public async Task OutboxDeadLetter_ConcurrentReplayOnlyOneWins()
    {
        using var c = Client();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var id = "o_replay_" + Guid.NewGuid().ToString("N")[..8];
        db.Outbox.Add(new OutboxEvent
        {
            Id = id,
            Type = "Test",
            Payload = "{}",
            Published = false,
            Attempts = 5,
            LastError = "terminal",
            DeadLetteredAt = DateTime.UtcNow,
            LeaseUntil = DateTime.UtcNow.AddMinutes(10),   // even an active lease must not corrupt replay
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var results = await Task.WhenAll(
            c.PostAsync($"/ops/outbox/{id}/replay", null),
            c.PostAsync($"/ops/outbox/{id}/replay", null));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var row = await db.Outbox.AsNoTracking().SingleAsync(o => o.Id == id);
        Assert.Equal(1, row.ReplayCount);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LeaseUntil);
    }

    [Fact]
    public async Task OpsEndpoints_RequireTokenWhenConfigured()
    {
        var previous = Environment.GetEnvironmentVariable("OPS_TOKEN");
        Environment.SetEnvironmentVariable("OPS_TOKEN", "test-ops-secret");
        try
        {
            using var c = Client();
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/ops/outbox/dead-letters")).StatusCode);
            var wrong = new HttpRequestMessage(HttpMethod.Get, "/ops/outbox/dead-letters");
            wrong.Headers.Add("X-Ops-Token", "wrong-token");
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(wrong)).StatusCode);
            var right = new HttpRequestMessage(HttpMethod.Get, "/ops/outbox/dead-letters");
            right.Headers.Add("X-Ops-Token", "test-ops-secret");
            Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(right)).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPS_TOKEN", previous);
        }
    }

    [Fact]
    public async Task PoisonMessagePassesThroughRetryQueueBeforeDeadLetter()
    {
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;
        using var c = Client();   // ensures the host (and topology) is up
        var id = "poison-retry-" + Guid.NewGuid().ToString("N");
        var factory = new ConnectionFactory { Uri = new Uri(RabbitUrl!) };
        using var conn = await factory.CreateConnectionAsync();
        await using var ch = await conn.CreateChannelAsync();
        var props = new BasicProperties
        {
            MessageId = id,
            Type = "PaymentReceived",
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
        };
        await ch.BasicPublishAsync("ledger.events", "payment.recorded", mandatory: true, props, Encoding.UTF8.GetBytes("not json"));

        // The classic TTL retry queue must observably hold the message
        // (passive declares only - consuming it would break the flow).
        var deadline = DateTime.UtcNow.AddSeconds(25);
        var sawRetry = false;
        while (DateTime.UtcNow < deadline && !sawRetry)
        {
            var ok = await ch.QueueDeclarePassiveAsync("ledger.notifications.retry");
            sawRetry = ok.MessageCount >= 1;
            if (!sawRetry) await Task.Delay(100);
        }
        Assert.True(sawRetry, "poison message never appeared in the retry queue");
    }

    [Fact]
    public async Task HangfireRunsAPersistentJob()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var old = new OutboxEvent
        {
            Id = "o_hangfire_" + Guid.NewGuid().ToString("N")[..8],
            Type = "Test",
            Payload = "{}",
            Published = true,
            CreatedAt = DateTime.UtcNow.AddDays(-8),
        };
        db.Outbox.Add(old);
        await db.SaveChangesAsync();

        // Enqueued in PostgreSQL and executed by the Hangfire server in this host.
        BackgroundJob.Enqueue<MaintenanceJobs>(j => j.PurgeOutbox());
        await WaitForAsync(async () => !await db.Outbox.AnyAsync(o => o.Id == old.Id));
    }

    [Fact]
    public async Task PaymentBroadcastsToTheBranchGroup()
    {
        if (string.IsNullOrWhiteSpace(RabbitUrl)) return;   // needs the broker and Redis
        using var c = Client();
        var b = await NewBranchAsync(c);
        var (p, c1, _) = await NewProgramAsync(c);
        var sid = await NewStudentAsync(c, b, p, [c1]);

        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "/hubs/ledger"), o =>
            {
                o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
            }).Build();
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<JsonElement>("ledger.changed",
            m => received.TrySetResult(m.GetProperty("branchId").GetString() ?? ""));
        await connection.StartAsync();
        await connection.InvokeAsync("SubscribeBranch", b);

        await PayAsync(c, sid, b, 100);
        var got = await received.Task.WaitAsync(TimeSpan.FromSeconds(25));
        Assert.Equal(b, got);
    }

    // DTOs
    record BranchResp(string Id, string Code, string Name);
    record CourseResp(string Id, string Name, long FeeAmount);
    record ProgramResp(string Id, string Name, List<CourseResp> Courses);
    record EnrollmentCourseResp(string CourseId, string CourseName, long FeeAmount);
    record EnrollResp(string Id, string StudentName, string BranchName, long TotalPayable);
    record StudentSummary(string Id, string StudentName, string Mobile, string ProgramName,
        long TotalPayable, long TotalPaid, long Due);
    record Envelope(EnrollmentFull Enrollment, List<PaymentResp> Payments, List<ReversalResp> Reversals);
    record ReversalResp(string Id, string PaymentId, string Reason, DateTime ReversedAt);
    record EnrollmentFull(string Id, string StudentName, string Mobile, long TotalFee, long DiscountAmount,
        long TotalPayable, long TotalPaid, long Due, decimal DiscountPercent, List<EnrollmentCourseResp> Courses);
    record PaymentResp(string Id, string EnrollmentId, string BranchId, long Amount, DateTime ReceivedAt, string ReceiptNo, bool IsReversed);
    record CollectionResp(string BranchId, string Date, string TimeZone, long TotalCollected, long TotalReversed,
        long Net, List<CollectionPay> Payments, List<CollectionRev> Reversals, int PaymentTotal, int ReversalTotal);
    record CollectionPay(string ReceiptNo, string StudentName, long Amount, DateTime ReceivedAt);
    record CollectionRev(string ReceiptNo, string StudentName, long Amount, DateTime ReversedAt, string Reason);
    record ProgramDueRow(string ProgramId, string ProgramName, long Due, int Enrollments);
    record BranchDueResp(string BranchId, string BranchName, long TotalDue, List<ProgramDueRow> ByProgram);
    record ReceiptResp(string PaymentId, string EnrollmentId, string ReceiptNo, string StudentName,
        string Mobile, string ProgramName, string BranchName, string BranchCode, long Amount,
        DateTime ReceivedAt, bool IsReversed, string? ReversalReason, DateTime? ReversedAt);
    record HealthResp(string Status, string Database, string? Redis);
    record OutboxDeadLetterResponse(string Id, string Type, int Attempts, string? LastError,
        DateTime CreatedAt, DateTime? DeadLetteredAt, bool Published,
        int ReplayCount, DateTime? LastReplayedAt);
}

public class LedgerFixture
{
    public string ConnectionString { get; }
    public LedgerFixture()
    {
        var env = Environment.GetEnvironmentVariable("DATABASE_URL");
        if (string.IsNullOrWhiteSpace(env))
            throw new InvalidOperationException("Set DATABASE_URL for integration tests.");
        var uri = new Uri(env);
        var userInfo = uri.UserInfo.Split(':');
        var b = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "",
            Pooling = false
        };
        ConnectionString = b.ConnectionString;
    }
}
