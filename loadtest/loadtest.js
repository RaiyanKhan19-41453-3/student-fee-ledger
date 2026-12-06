/**
 * Load test for the fee ledger — targets the riskiest rule:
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
  const suffix = Date.now().toString().slice(-6);

  // 1 branch with a 2-digit code
  const code = String(10 + (Number(suffix) % 80));
  const br = await api('/branches', { method: 'POST', body: { code, name: 'Load Branch ' + suffix } });
  if (br.status !== 201) throw new Error('branch failed ' + JSON.stringify(br));
  const branchId = br.data.id;

  // 1 program, 1 course with fee 1000
  const pr = await api('/programs', { method: 'POST', body: {
    name: 'Load Program ' + suffix, courses: [{ name: 'Course', feeAmount: 1000 }]
  } });
  if (pr.status !== 201) throw new Error('program failed ' + JSON.stringify(pr));
  const programId = pr.data.id, courseId = pr.data.courses[0].id;

  // 100 students, each payable 1000
  const students = [];
  for (let i = 0; i < 100; i++) {
    const r = await api('/students', { method: 'POST', body: {
      studentName: `Load Student ${i}`, mobile: `019${String(suffix)}${String(i).padStart(4, '0')}`,
      branchId, programId, courseIds: [courseId], discountPercent: 0
    } });
    if (r.status !== 201) throw new Error('student failed ' + JSON.stringify(r));
    students.push(r.data.id);
  }

  // 1000 concurrent payments of the FULL due (1000) — only 100 can succeed
  let created = 0, rejected = 0, other = 0;
  let idx = 0;
  const tasks = Array.from({ length: 1000 }, () => studentId => {
    const sid = studentId;
    return api(`/students/${sid}/payments`, {
      method: 'POST', headers: { 'X-Branch-Id': branchId }, body: { amount: 1000 }
    });
  });
  // use a worker pool over the student list (10 payments per student)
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
      else { other++; if (globalThis.__others) globalThis.__others[r.status] = (globalThis.__others[r.status]||0)+1; else globalThis.__others={[r.status]:1}; }
    }
  }));

  const today = new Date(Date.now() + 6 * 3600 * 1000).toISOString().slice(0, 10);
  const report = await api(`/branches/${branchId}/collections?date=${today}`);
  const seq = report.data.payments.map(p => Number(p.receiptNo.slice(2))).sort((a, b) => a - b);
  const gaps = seq.length ? (seq[seq.length - 1] - seq[0] + 1) - seq.length : 0;
  const dupes = seq.length - new Set(seq).size;

  console.log(JSON.stringify({
    branchCode: code, students: students.length, paymentsAttempted: 1000,
    created, rejected422: rejected, other, otherCodes: globalThis.__others || {},
    receiptsChecked: seq.length, firstReceipt: seq[0], lastReceipt: seq[seq.length - 1],
    gaps, duplicates: dupes, wallSeconds: ((Date.now() - t0) / 1000).toFixed(1)
  }, null, 2));
})().catch(e => { console.error(e); process.exit(1); });
