import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import {
  Badge, Button, Group, NumberInput, Paper, SimpleGrid, Table, Text, TextInput, Title,
} from '@mantine/core'
import ScrollTable from '../../components/ScrollTable.jsx'
import { apiFetch, bdTime, friendlyMessage, money, newIdempotencyKey } from '../../lib/api.js'
import { dhakaLocalToUtc } from '../../lib/time.js'
import { useLedger } from '../../context/LedgerContext.jsx'

export default function StudentDetailsPage() {
  const { studentId } = useParams()
  const { branch, run, busy, setErr } = useLedger()
  const [detail, setDetail] = useState(null)
  const [loadFailed, setLoadFailed] = useState(false)
  const [form, setForm] = useState({})
  // One key per logical payment attempt: a retry after a timeout cannot double-charge.
  const paymentKey = useRef(null)

  const load = useCallback(async () => {
    setDetail(await apiFetch(`/students/${studentId}`))
    setLoadFailed(false)
  }, [studentId])

  useEffect(() => {
    load().catch(e => { setLoadFailed(true); setErr(friendlyMessage(e)) })
  }, [load, setErr])

  async function pay() {
    paymentKey.current ??= newIdempotencyKey()
    const ok = await run(async () => {
      await apiFetch(`/students/${detail.enrollment.id}/payments`, {
        method: 'POST', branchId: branch?.id, idempotencyKey: paymentKey.current,
        body: { amount: Number(form.amount), receivedAt: dhakaLocalToUtc(form.receivedAt) }
      })
      setForm({})
      await load()
    }, 'Payment recorded.')
    if (ok) paymentKey.current = null
  }

  async function reverse(paymentId) {
    await run(async () => {
      await apiFetch(`/payments/${paymentId}/reversal`, { method: 'POST', body: { reason: form.reason } })
      setForm({})
      await load()
    }, 'Payment reversed.')
  }

  if (loadFailed) return <Text c="dimmed">Could not load this student. <Link to="/students">Back to the list</Link>.</Text>
  if (!detail?.enrollment) return <Text c="dimmed">Loading student…</Text>
  const e = detail.enrollment
  // Show each reversal next to its payment, not just a REVERSED badge.
  const reversalOf = Object.fromEntries((detail.reversals || []).map(r => [r.paymentId, r]))

  return <>
    <Button component={Link} to="/students" variant="subtle" size="xs" mb="sm">← Back to student list</Button>
    <Group justify="space-between" mb="md">
      <div>
        <Title order={3}>{e.studentName}</Title>
        <Text c="dimmed">{e.mobile} · {e.programName}</Text>
      </div>
      <Badge size="lg" color={e.due > 0 ? 'orange' : 'green'}>Due {money(e.due)}</Badge>
    </Group>

    <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
      <Paper p="sm" withBorder><Text size="xs" c="dimmed">Payable</Text><Text fw={700}>{money(e.totalPayable)}</Text></Paper>
      <Paper p="sm" withBorder><Text size="xs" c="dimmed">Collected</Text><Text fw={700}>{money(e.totalPaid)}</Text></Paper>
      <Paper p="sm" withBorder><Text size="xs" c="dimmed">Discount</Text><Text fw={700}>{e.discountPercent}% = {money(e.discountAmount)}</Text></Paper>
    </SimpleGrid>

    <Paper p="md" withBorder radius="md" mb="md">
      <Title order={5} mb="sm">Take money</Title>
      <Group align="flex-end">
        <NumberInput label="Amount (whole Taka)" min={1} decimalScale={0} allowDecimal={false} value={form.amount ?? 0}
          onChange={v => setForm({ ...form, amount: v })} />
        <TextInput type="datetime-local" label="Received at (optional, Dhaka time)" value={form.receivedAt || ''}
          onChange={e => setForm({ ...form, receivedAt: e.target.value })} />
        <Button loading={busy} disabled={!branch || e.due <= 0 || !form.amount} onClick={pay}>Take money</Button>
      </Group>
    </Paper>

    <Title order={5} mb="sm">Payments & reversals</Title>
    <TextInput mb="sm" label="Reason for the next reversal (required)"
      placeholder="e.g. Wrong student / wrong amount"
      value={form.reason || ''} onChange={e => setForm({ ...form, reason: e.target.value })} />
    <Paper withBorder radius="md">
      <ScrollTable striped>
        <Table.Thead><Table.Tr>
          <Table.Th>Receipt</Table.Th><Table.Th>Branch</Table.Th><Table.Th>Amount</Table.Th>
          <Table.Th>Received (Dhaka)</Table.Th><Table.Th>Status</Table.Th><Table.Th />
        </Table.Tr></Table.Thead>
        <Table.Tbody>{detail.payments.map(p => (
          <Table.Tr key={p.id}>
            <Table.Td>{p.receiptNo}</Table.Td><Table.Td>{p.branchId}</Table.Td><Table.Td>{money(p.amount)}</Table.Td>
            <Table.Td>{bdTime(p.receivedAt)}</Table.Td>
            <Table.Td>
              <Badge color={p.isReversed ? 'gray' : 'green'}>{p.isReversed ? 'REVERSED' : 'ACTIVE'}</Badge>
              {p.isReversed && reversalOf[p.id] && <Text size="xs" c="dimmed" mt={4}>
                {bdTime(reversalOf[p.id].reversedAt)} · {reversalOf[p.id].reason}
              </Text>}
            </Table.Td>
            <Table.Td>
              <Group gap="xs">
                <Button component={Link} to={`/receipts/${p.receiptNo}`} size="xs" variant="subtle">Print</Button>
                {!p.isReversed && <Button size="xs" variant="light" color="red" loading={busy}
                  disabled={!form.reason?.trim()} onClick={() => reverse(p.id)}>Reverse</Button>}
              </Group>
            </Table.Td>
          </Table.Tr>
        ))}</Table.Tbody>
      </ScrollTable>
    </Paper>
  </>
}
