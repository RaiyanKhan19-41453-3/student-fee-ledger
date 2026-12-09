/**
 * Load test for the fee ledger - targets the riskiest rule:
 * gap-free, branch-coded, duplicate-free receipt numbers under concurrency,
 * plus no overpayment when many cashiers hit the same student.
 *
 * Usage: node loadtest.js [baseUrl]
 */
const BASE = process.argv[2] || 'http://localhost:8080';

async function api(path, opts = {}) {
  const r = await fetch(BASE + path, {
    method: opts.method || 'GET',
    headers: { 'Content-Type': 'application/json', ...(opts.headers || {}) },
    body: opts.body ? JSON.stringify(opts.body) : undefined,
  });
  const text = await r.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null } catch {}
  return { status: r.status, data };
}

(async () => {
  const t0 = Date.now();
  const stamp = Date.now().toString();          // unique per run, not repeating every ~17 min
  const suffix = stamp.slice(-6);

  // 1 branch with a 2-digit code; codes are unique, so retry on collision
  // with an earlier run instead of failing the whole load test. The full
  // 00-99 range keeps many repeat runs possible before codes exhaust.
  let br, code = Number(suffix) % 100;
  for (let attempt = 0; attempt < 100; attempt++, code = code >= 99 ? 0 : code + 1) {
    br = await api('/branches', { method: 'POST', body: { code: String(code).padStart(2, '0'), name: `Load Branch ${stamp}-${attempt}` } });
    if (br.status === 201) break;
    if (br.status !== 409) throw new Error('branch failed ' + JSON.stringify(br));
  }
  if (br.status !== 201) throw new Error('no free branch code: ' + JSON.stringify(br));
  code = br.data.code;
  const branchId = br.data.id;

  // 1 program, 1 course with fee 1000
  const pr = await api('/programs', { method: 'POST', body: {
    name: 'Load Program ' + stamp, courses: [{ name: 'Course', feeAmount: 1000 }]
  } });
  if (pr.status !== 201) throw new Error('program failed ' + JSON.stringify(pr));
  const programId = pr.data.id, courseId = pr.data.courses[0].id;

  // 100 students, each payable 1000
  const students = [];
  for (let i = 0; i < 100; i++) {
    const r = await api('/students', { method: 'POST', body: {
      // exactly 20 chars, unique per run
      studentName: `Load Student ${i}`, mobile: `019${stamp}${String(i).padStart(4, '0')}`,
      branchId, programId, courseIds: [courseId], discountPercent: 0
    } });
    if (r.status !== 201) throw new Error('student failed ' + JSON.stringify(r));
    students.push(r.data.id);
  }

  // Mixed mode (`node loadtest.js <base> mixed`): concurrent payments AND
  // reversals with accounting the script verifies itself at the end:
  //   A (40 students): 3x full-pay attempts each, then 2x reversal attempts
  //     per created payment -> exactly one 201, one 409 per payment.
  //   B (30 students): 400 then 600 partial payments.
  //   C (30 students): overpay attempts only (all 422).
  // Expected: 100 created (70000 collected), 140x422, 40 reversed (40000),
  // net 30000, receipts 1..100 gapless despite reversals, dues A/C=1000 B=0.
  if (process.argv[3] === 'mixed') {
    const createdList = [];
    let n422 = 0, other = 0;
    const others = {};
    const bump = (s) => { if (s === 422) n422++; else { other++; others[s] = (others[s] || 0) + 1; } };
    const pay = (sid, amount) => api(`/students/${sid}/payments`, {
      method: 'POST', headers: { 'X-Branch-Id': branchId }, body: { amount }
    });
    const pool = async (tasks, workers = 20) => {
      let i = 0;
      await Promise.all(Array.from({ length: workers }, async () => {
        while (i < tasks.length) await tasks[i++]();
      }));
    };

    const phase1 = [];
    students.forEach((sid, idx) => {
      if (idx < 40) {
        for (let k = 0; k < 3; k++) phase1.push(async () => {
          const r = await pay(sid, 1000);
          if (r.status === 201) createdList.push({ id: r.data.id, student: sid, amount: 1000, receipt: r.data.receiptNo, group: 'A' });
          else bump(r.status);
        });
      } else if (idx < 70) {
        phase1.push(async () => {
          for (const amount of [400, 600]) {
            const r = await pay(sid, amount);
            if (r.status === 201) createdList.push({ id: r.data.id, student: sid, amount, receipt: r.data.receiptNo, group: 'B' });
            else bump(r.status);
          }
        });
      } else {
        for (let k = 0; k < 2; k++) phase1.push(async () => bump((await pay(sid, 1500)).status));
      }
    });
    await pool(phase1);

    let rev201 = 0, rev409 = 0, revOther = 0;
    const createdA = createdList.filter(c => c.group === 'A');
    const phase2 = createdA.flatMap(c => [0, 1].map(() => async () => {
      const r = await api(`/payments/${c.id}/reversal`, { method: 'POST', body: { reason: 'Mixed load reversal' } });
      if (r.status === 201) rev201++;
      else if (r.status === 409) rev409++;
      else revOther++;
    }));
    await pool(phase2);

    const today = new Date(Date.now() + 6 * 3600 * 1000).toISOString().slice(0, 10);
    const report = await api(`/branches/${branchId}/collections?date=${today}`);
    const seq = report.data.payments.map(p => Number(p.receiptNo.slice(2))).sort((a, b) => a - b);
    const gaps = seq.length ? (seq[seq.length - 1] - seq[0] + 1) - seq.length : 0;
    const dupes = seq.length - new Set(seq).size;

    const list = await api('/students?search=019' + stamp);
    const byId = new Map(list.data.map(s => [s.id, s]));
    let dueMismatches = 0;
    students.forEach((sid, idx) => {
      const s = byId.get(sid);
      const wantPaid = idx >= 40 && idx < 70 ? 1000 : 0;
      if (!s || s.totalPaid !== wantPaid || s.due !== 1000 - wantPaid) dueMismatches++;
    });

    const collected = createdList.reduce((a, c) => a + c.amount, 0);
    const summary = {
      mode: 'mixed', branchCode: code, students: students.length,
      paymentAttempts: 240, created: createdList.length, rejected422: n422, other, otherCodes: others,
      reversalAttempts: createdA.length * 2, reversed201: rev201, reversed409: rev409, reversalOther: revOther,
      expectedCollected: collected, reportCollected: report.data.totalCollected,
      expectedReversed: rev201 * 1000, reportReversed: report.data.totalReversed, reportNet: report.data.net,
      receiptsChecked: seq.length, gaps, duplicates: dupes, dueMismatches,
      wallSeconds: ((Date.now() - t0) / 1000).toFixed(1),
    };
    console.log(JSON.stringify(summary, null, 2));
    const ok = summary.other === 0 && revOther === 0 && rev201 === 40 && rev409 === 40
      && report.data.totalCollected === collected && report.data.totalReversed === rev201 * 1000
      && report.data.net === collected - rev201 * 1000
      && gaps === 0 && dupes === 0 && dueMismatches === 0 && createdList.length === 100;
    if (!ok) throw new Error('mixed load invariants violated: ' + JSON.stringify(summary));
    return;
  }

  // 1000 payment attempts of the FULL due (1000) through a concurrent worker
  // pool (10 attempts per student) - exactly one per student can succeed.
  let created = 0, rejected = 0, other = 0;
  const others = {};
  const jobs = [];
  for (const sid of students) for (let k = 0; k < 10; k++) jobs.push(sid);
  await Promise.all(Array.from({ length: 50 }, async () => {
    while (jobs.length) {
      const sid = jobs.pop();
      const r = await api(`/students/${sid}/payments`, {
        method: 'POST', headers: { 'X-Branch-Id': branchId }, body: { amount: 1000 }
      });
      if (r.status === 201) created++;
      else if (r.status === 422) rejected++;
      else { other++; others[r.status] = (others[r.status] || 0) + 1; }
    }
  }));

  const today = new Date(Date.now() + 6 * 3600 * 1000).toISOString().slice(0, 10);
  const report = await api(`/branches/${branchId}/collections?date=${today}`);
  const seq = report.data.payments.map(p => Number(p.receiptNo.slice(2))).sort((a, b) => a - b);
  const gaps = seq.length ? (seq[seq.length - 1] - seq[0] + 1) - seq.length : 0;
  const dupes = seq.length - new Set(seq).size;

  console.log(JSON.stringify({
    branchCode: code, students: students.length, paymentsAttempted: 1000,
    created, rejected422: rejected, other, otherCodes: others,
    receiptsChecked: seq.length, firstReceipt: seq[0], lastReceipt: seq[seq.length - 1],
    gaps, duplicates: dupes, wallSeconds: ((Date.now() - t0) / 1000).toFixed(1)
  }, null, 2));
})().catch(e => { console.error(e); process.exit(1); });
