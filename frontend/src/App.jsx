import { useCallback, useEffect, useRef, useState } from 'react'
import {
  AppShell, Group, Select, Tabs, Title, Text, Paper, Button, TextInput,
  NumberInput, Table, Badge, Alert, Divider, SimpleGrid, ActionIcon,
} from '@mantine/core'
import { IconCash, IconPlus, IconTrash, IconWallet } from '@tabler/icons-react'
import { apiFetch, getBranch, setBranch, bdTime, money, friendlyMessage } from './api.js'
import { dhakaToday, dhakaLocalToUtc } from './time.js'
import { allocateDiscount } from './money.js'
import { draftToCourses } from './program.js'

export default function App() {
  const [branch, setB] = useState(getBranch())
  const [branches, setBranches] = useState([])
  const [programs, setPrograms] = useState([])
  const [students, setStudents] = useState([])
  const [search, setSearch] = useState('')
  const [detail, setDetail] = useState(null)
  const [collection, setCollection] = useState(null)
  const [date, setDate] = useState(dhakaToday())
  const [dueReport, setDueReport] = useState(null)
  const [tab, setTab] = useState('enroll')
  const [busy, setBusy] = useState(false)
  const [err, setErr] = useState('')
  const [notice, setNotice] = useState('')
  const [form, setForm] = useState({})
  // A ref lock closes the double-click window that React state updates leave open.
  const actionLock = useRef(false)

  const loadSetup = useCallback(async () => {
    try {
      const [b, p] = await Promise.all([apiFetch('/branches'), apiFetch('/programs')])
      setBranches(b); setPrograms(p)
      // A branch remembered in localStorage may no longer exist (e.g. after a DB
      // reset). Never keep paying under a stale branch id.
      if (b.length && !b.some(x => x.id === branch?.id)) { setB(b[0]); setBranch(b[0]) }
    } catch (e) { setErr(friendlyMessage(e)) }
  }, [branch])

  const loadStudents = useCallback(async () => {
    try { setStudents(await apiFetch('/students' + (search ? `?search=${encodeURIComponent(search)}` : ''))) }
    catch (e) { setErr(friendlyMessage(e)) }
  }, [search])

  useEffect(() => { loadSetup() }, [])
  useEffect(() => { loadStudents() }, [loadStudents])

  async function run(fn, ok) {
    if (actionLock.current) return          // rapid second click: ignore it
    actionLock.current = true
    setBusy(true); setErr(''); setNotice('')
    try { await fn(); if (ok) setNotice(ok) }
    catch (e) { setErr(friendlyMessage(e)) }
    finally { actionLock.current = false; setBusy(false) }
  }

  async function createBranch() {
    await run(async () => {
      await apiFetch('/branches', { method: 'POST', body: { code: form.bcode, name: form.bname } })
      setForm({}); await loadSetup()
    }, 'Branch created.')
  }
  async function createProgram() {
    const courses = draftToCourses(form.courseDraft)
    if (!courses) return
    await run(async () => {
      await apiFetch('/programs', { method: 'POST', body: { name: form.pname.trim(), courses } })
      setForm({}); await loadSetup()
    }, 'Program created.')
  }
  // Draft rows: add / edit / remove freely until the program is saved.
  const setDraft = fn => setForm(f => ({ ...f, courseDraft: fn(f.courseDraft || []) }))
  const addCourseRow = () => setDraft(d => [...d, { name: '', fee: '' }])
  const updateCourseRow = (i, patch) => setDraft(d => d.map((r, j) => j === i ? { ...r, ...patch } : r))
  const removeCourseRow = i => setDraft(d => d.filter((_, j) => j !== i))
  async function patchFee(id) {
    await run(async () => { await apiFetch(`/courses/${id}`, { method: 'PATCH', body: { feeAmount: Number(form.newFee) } }); setForm({}); await loadSetup() }, 'Fee updated — existing students unchanged.')
  }
  async function enroll() {
    await run(async () => {
      const r = await apiFetch('/students', { method: 'POST', body: {
        studentName: form.sname, mobile: form.mobile, branchId: branch?.id,
        programId: form.programId, courseIds: form.courseIds || [],
        discountPercent: Number(form.discount || 0)
      } })
      // Keep the Admission tab open so the course-wise fee / discount / payable
      // preview required by the brief is actually visible after Save.
      setForm({}); setDetail({ enrollment: r, payments: [], reversals: [] }); await loadStudents()
    }, 'Admission saved.')
  }
  async function openStudent(id) {
    await run(async () => { setDetail(await apiFetch(`/students/${id}`)) })
  }
  async function pay() {
    if (!detail) return
    await run(async () => {
      await apiFetch(`/students/${detail.enrollment.id}/payments`, {
        method: 'POST', branchId: branch?.id,
        body: { amount: Number(form.amount), receivedAt: dhakaLocalToUtc(form.receivedAt) }
      })
      setForm({}); setDetail(await apiFetch(`/students/${detail.enrollment.id}`)); await loadStudents()
    }, 'Payment recorded.')
  }
  async function reverse(paymentId) {
    await run(async () => {
      await apiFetch(`/payments/${paymentId}/reversal`, { method: 'POST', body: { reason: form.reason } })
      setForm({}); setDetail(await apiFetch(`/students/${detail.enrollment.id}`)); await loadStudents()
    }, 'Payment reversed.')
  }
  async function loadCollection() {
    if (!branch) return
    await run(async () => { setCollection(await apiFetch(`/branches/${branch.id}/collections?date=${date}`)) })
  }
  async function loadDues() {
    if (!branch) return
    await run(async () => { setDueReport(await apiFetch(`/branches/${branch.id}/dues`)) })
  }

  const chosenProgram = programs.find(p => p.id === form.programId)

  return (
    <AppShell header={{ height: 60 }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between">
          <Group><IconWallet size={22} color="var(--mantine-color-blue-6)" /><Title order={4}>Student Fee & Due Ledger</Title></Group>
          <Group>
            <Text size="sm" c="dimmed">Cashier branch</Text>
            <Select data={branches.map(b => ({ value: b.id, label: `${b.code} — ${b.name}` }))}
              value={branch?.id || null} placeholder="Select branch" w={260}
              onChange={v => { const b = branches.find(x => x.id === v) || null; setB(b); setBranch(b) }} />
          </Group>
        </Group>
      </AppShell.Header>
      <AppShell.Main>
        {err && <Alert color="red" mb="md">{err}</Alert>}
        {notice && <Alert color="green" mb="md">{notice}</Alert>}

        <Tabs value={tab} onChange={setTab} variant="pills" radius="md">
          <Tabs.List>
            <Tabs.Tab value="enroll">Admission</Tabs.Tab>
            <Tabs.Tab value="students">Student list</Tabs.Tab>
            <Tabs.Tab value="detail">Student details</Tabs.Tab>
            <Tabs.Tab value="collection">Daily collection</Tabs.Tab>
            <Tabs.Tab value="setup">Setup (admin)</Tabs.Tab>
          </Tabs.List>

          <Tabs.Panel value="enroll" pt="md">
            <Paper p="md" withBorder radius="md" mb="md">
              <Title order={4} mb="sm">New admission</Title>
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(220px,1fr))', gap: 12 }}>
                <TextInput label="Student name" value={form.sname || ''} onChange={e => setForm({ ...form, sname: e.target.value })} />
                <TextInput label="Mobile" value={form.mobile || ''} onChange={e => setForm({ ...form, mobile: e.target.value })} />
                <Select label="Program" data={programs.map(p => ({ value: p.id, label: p.name }))}
                  value={form.programId || null} onChange={v => setForm({ ...form, programId: v, courseIds: [] })} />
                <NumberInput label="Discount %" min={0} max={100} decimalScale={2} value={form.discount ?? 0}
                  onChange={v => setForm({ ...form, discount: v })} />
              </div>
              {chosenProgram && <>
                <Divider label="Choose courses" labelPosition="left" my="md" />
                <Group>
                  {chosenProgram.courses.map(c => (
                    <Button key={c.id} size="sm" variant={(form.courseIds || []).includes(c.id) ? 'filled' : 'light'}
                      onClick={() => {
                        const ids = form.courseIds || []
                        setForm({ ...form, courseIds: ids.includes(c.id) ? ids.filter(x => x !== c.id) : [...ids, c.id] })
                      }}>
                      {c.name} · {money(c.feeAmount)}
                    </Button>
                  ))}
                </Group>
              </>}
              <Button mt="md" loading={busy} disabled={!branch || !form.programId || !(form.courseIds || []).length} onClick={enroll}>Save admission</Button>
            </Paper>
            {detail?.enrollment && (() => {
              const e = detail.enrollment
              // Display-only split of the ONE rounded total discount; the stored
              // totals below remain authoritative and always match.
              const shares = allocateDiscount(e.courses.map(c => c.feeAmount), e.discountAmount)
              return <Paper p="md" withBorder radius="md">
                <Title order={5}>Preview — {e.studentName}</Title>
                <Table mt="sm">
                  <Table.Thead><Table.Tr><Table.Th>Course</Table.Th><Table.Th>Fee (snapshot)</Table.Th><Table.Th>Discount</Table.Th><Table.Th>Payable</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>{e.courses.map((c, i) =>
                    <Table.Tr key={c.courseId}><Table.Td>{c.courseName}</Table.Td><Table.Td>{money(c.feeAmount)}</Table.Td>
                      <Table.Td>-{money(shares[i])}</Table.Td><Table.Td>{money(c.feeAmount - shares[i])}</Table.Td></Table.Tr>)}
                    <Table.Tr><Table.Td fw={700}>Total</Table.Td><Table.Td fw={700}>{money(e.totalFee)}</Table.Td>
                      <Table.Td fw={700}>-{money(e.discountAmount)}</Table.Td><Table.Td fw={700}>{money(e.totalPayable)}</Table.Td></Table.Tr>
                  </Table.Tbody>
                </Table>
                <Text mt="sm">Discount {e.discountPercent}% · rounded once on the total (half-up), then split for display only.</Text>
                <Title order={4} mt="sm">Payable {money(e.totalPayable)}</Title>
              </Paper>
            })()}
          </Tabs.Panel>

          <Tabs.Panel value="students" pt="md">
            <Group mb="md">
              <TextInput placeholder="Search name or mobile" value={search} onChange={e => setSearch(e.target.value)} w={320} />
              <Button variant="light" onClick={loadStudents}>Search</Button>
            </Group>
            <Paper withBorder radius="md">
              <Table striped highlightOnHover>
                <Table.Thead><Table.Tr><Table.Th>Name</Table.Th><Table.Th>Mobile</Table.Th><Table.Th>Program</Table.Th><Table.Th>Payable</Table.Th><Table.Th>Paid</Table.Th><Table.Th>Due</Table.Th><Table.Th /></Table.Tr></Table.Thead>
                <Table.Tbody>{students.map(s => (
                  <Table.Tr key={s.id}>
                    <Table.Td>{s.studentName}</Table.Td><Table.Td>{s.mobile}</Table.Td><Table.Td>{s.programName}</Table.Td>
                    <Table.Td>{money(s.totalPayable)}</Table.Td><Table.Td>{money(s.totalPaid)}</Table.Td>
                    <Table.Td><Badge color={s.due > 0 ? 'orange' : 'green'}>{money(s.due)}</Badge></Table.Td>
                    <Table.Td><Button size="xs" variant="light" onClick={async () => { await openStudent(s.id); setTab('detail') }}>Details</Button></Table.Td>
                  </Table.Tr>
                ))}</Table.Tbody>
              </Table>
            </Paper>
          </Tabs.Panel>

          <Tabs.Panel value="detail" pt="md">
            {!detail?.enrollment ? <Text c="dimmed">Open a student from the list.</Text> : <>
              <Group justify="space-between" mb="md">
                <div><Title order={3}>{detail.enrollment.studentName}</Title><Text c="dimmed">{detail.enrollment.mobile} · {detail.enrollment.programName}</Text></div>
                <Badge size="lg" color={detail.enrollment.due > 0 ? 'orange' : 'green'}>Due {money(detail.enrollment.due)}</Badge>
              </Group>
              <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
                <Paper p="sm" withBorder><Text size="xs" c="dimmed">Payable</Text><Text fw={700}>{money(detail.enrollment.totalPayable)}</Text></Paper>
                <Paper p="sm" withBorder><Text size="xs" c="dimmed">Collected</Text><Text fw={700}>{money(detail.enrollment.totalPaid)}</Text></Paper>
                <Paper p="sm" withBorder><Text size="xs" c="dimmed">Discount</Text><Text fw={700}>{detail.enrollment.discountPercent}% = {money(detail.enrollment.discountAmount)}</Text></Paper>
              </SimpleGrid>

              <Paper p="md" withBorder radius="md" mb="md">
                <Title order={5} mb="sm"><Group gap={6}><IconCash size={18} /> Take money</Group></Title>
                <Group align="flex-end">
                  <NumberInput label="Amount (whole Taka)" min={1} value={form.amount ?? 0} onChange={v => setForm({ ...form, amount: v })} />
                  <TextInput type="datetime-local" label="Received at (optional, Dhaka time)" value={form.receivedAt || ''}
                    onChange={e => setForm({ ...form, receivedAt: e.target.value })} />
                  <Button loading={busy} disabled={!branch || detail.enrollment.due <= 0 || !form.amount} onClick={pay}>Take money</Button>
                </Group>
              </Paper>

              <Title order={5} mb="sm">Payments & reversals</Title>
              <TextInput mb="sm" label="Reason for the next reversal (required)" placeholder="e.g. Wrong student / wrong amount"
                value={form.reason || ''} onChange={e => setForm({ ...form, reason: e.target.value })} />
              <Paper withBorder radius="md">
                <Table striped>
                  <Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Branch</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Received (Dhaka)</Table.Th><Table.Th>Status</Table.Th><Table.Th /></Table.Tr></Table.Thead>
                  <Table.Tbody>{detail.payments.map(p => (
                    <Table.Tr key={p.id}>
                      <Table.Td>{p.receiptNo}</Table.Td><Table.Td>{p.branchId}</Table.Td><Table.Td>{money(p.amount)}</Table.Td>
                      <Table.Td>{bdTime(p.receivedAt)}</Table.Td>
                      <Table.Td><Badge color={p.isReversed ? 'gray' : 'green'}>{p.isReversed ? 'REVERSED' : 'ACTIVE'}</Badge></Table.Td>
                      <Table.Td>{!p.isReversed && <Button size="xs" variant="light" color="red" loading={busy}
                        disabled={!form.reason?.trim()} onClick={() => reverse(p.id)}>Reverse</Button>}</Table.Td>
                    </Table.Tr>
                  ))}</Table.Tbody>
                </Table>
              </Paper>
            </>}
          </Tabs.Panel>

          <Tabs.Panel value="collection" pt="md">
            <Group mb="md">
              <TextInput type="date" label="Collection date (Dhaka day)" value={date} onChange={e => setDate(e.target.value)} />
              <Button mt="sm" loading={busy} disabled={!branch} onClick={loadCollection}>Load report</Button>
              <Button mt="sm" variant="light" disabled={!branch} onClick={loadDues}>Branch dues</Button>
            </Group>
            {collection && <Paper p="md" withBorder radius="md" mb="md">
              <Title order={4}>{collection.date} · {collection.timeZone}</Title>
              <Text>Collected {money(collection.totalCollected)} · Reversed {money(collection.totalReversed)} · Net {money(collection.net)}</Text>
              <Divider my="sm" />
              <Table><Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Received</Table.Th></Table.Tr></Table.Thead>
                <Table.Tbody>{collection.payments.map(p => <Table.Tr key={p.receiptNo}><Table.Td>{p.receiptNo}</Table.Td><Table.Td>{p.studentName}</Table.Td><Table.Td>{money(p.amount)}</Table.Td><Table.Td>{bdTime(p.receivedAt)}</Table.Td></Table.Tr>)}</Table.Tbody></Table>
              {collection.reversals.length > 0 && <>
                <Divider my="sm" label="Reversed on this day" labelPosition="left" />
                <Table><Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Reversed</Table.Th><Table.Th>Reason</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>{collection.reversals.map(r => <Table.Tr key={r.receiptNo}><Table.Td>{r.receiptNo}</Table.Td><Table.Td>{r.studentName}</Table.Td><Table.Td>-{money(r.amount)}</Table.Td><Table.Td>{bdTime(r.reversedAt)}</Table.Td><Table.Td>{r.reason}</Table.Td></Table.Tr>)}</Table.Tbody></Table>
              </>}
            </Paper>}
            {dueReport && <Paper p="md" withBorder radius="md">
              <Title order={4}>Due by program · total {money(dueReport.totalDue)}</Title>
              {dueReport.byProgram.map(p => <Text key={p.programId}>{p.programName}: {money(p.due)} ({p.students} students)</Text>)}
            </Paper>}
          </Tabs.Panel>

          <Tabs.Panel value="setup" pt="md">
            <SimpleGrid cols={{ base: 1, md: 3 }}>
              <Paper p="md" withBorder radius="md">
                <Title order={5} mb="sm">New branch</Title>
                <TextInput label="Code (2 digits)" placeholder="01" maxLength={2} value={form.bcode || ''} onChange={e => setForm({ ...form, bcode: e.target.value })} />
                <TextInput label="Name" placeholder="Dhaka - Dhanmondi" mt="sm" value={form.bname || ''} onChange={e => setForm({ ...form, bname: e.target.value })} />
                <Button mt="sm" loading={busy} onClick={createBranch} disabled={!form.bcode || !form.bname}>Create</Button>
              </Paper>
              <Paper p="md" withBorder radius="md">
                <Title order={5} mb="sm">New program</Title>
                <TextInput label="Program name" placeholder="Web Development - Spring 2027" value={form.pname || ''} onChange={e => setForm({ ...form, pname: e.target.value })} />

                <Text size="sm" fw={500} mt="sm">Courses</Text>
                {(form.courseDraft || []).length === 0 &&
                  <Text size="xs" c="dimmed">No courses yet — add at least one.</Text>}
                {(form.courseDraft || []).map((row, i) => (
                  <Group key={i} align="flex-end" mt="xs" wrap="nowrap">
                    <TextInput label={i === 0 ? 'Course name' : undefined} placeholder="Frontend"
                      style={{ flex: 2 }} value={row.name}
                      onChange={e => updateCourseRow(i, { name: e.target.value })} />
                    <NumberInput label={i === 0 ? 'Fee (Taka)' : undefined} placeholder="5000" min={1}
                      style={{ flex: 1 }} value={row.fee}
                      onChange={v => updateCourseRow(i, { fee: v })} />
                    <ActionIcon color="red" variant="light" size="lg" aria-label="Remove course"
                      onClick={() => removeCourseRow(i)}><IconTrash size={16} /></ActionIcon>
                  </Group>
                ))}

                <Group mt="sm">
                  <Button variant="light" leftSection={<IconPlus size={16} />} onClick={addCourseRow}>Add course</Button>
                  <Button loading={busy} onClick={createProgram}
                    disabled={!form.pname?.trim() || !draftToCourses(form.courseDraft)}>Create program</Button>
                </Group>
              </Paper>
              <Paper p="md" withBorder radius="md">
                <Title order={5} mb="sm">Change course fee</Title>
                <Select label="Course" data={programs.flatMap(p => p.courses.map(c => ({ value: c.id, label: `${c.name} — ${money(c.feeAmount)}` })))}
                  value={form.courseId || null} onChange={v => setForm({ ...form, courseId: v })} />
                <NumberInput label="New fee" min={1} mt="sm" value={form.newFee ?? 0} onChange={v => setForm({ ...form, newFee: v })} />
                <Button mt="sm" loading={busy} disabled={!form.courseId || !form.newFee} onClick={() => patchFee(form.courseId)}>Update</Button>
              </Paper>
            </SimpleGrid>
            <Divider label="Programs" labelPosition="left" my="lg" />
            {programs.map(p => <Paper key={p.id} p="sm" withBorder mb="xs" radius="md">
              <Text fw={600}>{p.name}</Text>
              <Group gap="xs">{p.courses.map(c => <Badge key={c.id} variant="light">{c.name}: {money(c.feeAmount)}</Badge>)}</Group>
            </Paper>)}
          </Tabs.Panel>
        </Tabs>
      </AppShell.Main>
    </AppShell>
  )
}
