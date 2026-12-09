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
    br = await api('/branches', { method: 'POST', body: { code: String(code), name: `Load Branch ${stamp}-${attempt}` } });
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
