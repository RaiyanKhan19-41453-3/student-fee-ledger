import { useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import {
  Badge, Button, Group, NumberInput, Paper, SimpleGrid, Table, Text, TextInput, Title,
} from '@mantine/core'
import { ApiError, apiFetch, bdTime, friendlyMessage, money, newIdempotencyKey } from '../../lib/api'
import { dhakaLocalToUtc } from '../../lib/time'
import { useLedger } from '../../context/LedgerContext'
import { queryKeys, useStudent } from '../../hooks/queries'
import { useGuardedMutation } from '../../hooks/useGuardedMutation'
import ScrollTable from '../../components/ScrollTable'
import type { Payment, Reversal } from '../../lib/types'

interface PaymentForm {
  amount?: number | string
  receivedAt?: string
  reason?: string
}

export default function StudentDetailsPage() {
  const { studentId = '' } = useParams<{ studentId: string }>()
  const { branch, setErr, setNotice } = useLedger()
  const studentQ = useStudent(studentId)
  const qc = useQueryClient()
  const [form, setForm] = useState<PaymentForm>({})
  // One key per logical payment attempt: a retry after a timeout cannot double-charge.
  const paymentKey = useRef<string | null>(null)

  const refresh = () => {
    void qc.invalidateQueries({ queryKey: queryKeys.student(studentId) })
    void qc.invalidateQueries({ queryKey: queryKeys.studentsAll })
  }

  const pay = useGuardedMutation<Payment, { amount: number; receivedAt?: string }>({
    mutationFn: body => apiFetch<Payment>(`/students/${studentQ.data?.enrollment.id}/payments`, {
      method: 'POST', branchId: branch?.id, idempotencyKey: paymentKey.current ?? undefined, body
    }),
    onSuccess: () => {
      paymentKey.current = null
      setForm({})
      setNotice('Payment recorded.')
      refresh()
    },
    onError: e => setErr(friendlyMessage(e)),
  })

  const reverse = useGuardedMutation<Reversal, string>({
    mutationFn: paymentId => apiFetch<Reversal>(`/payments/${paymentId}/reversal`, {
      method: 'POST', body: { reason: form.reason }
    }),
    onSuccess: () => { setForm({}); setNotice('Payment reversed.'); refresh() },
    onError: e => setErr(friendlyMessage(e)),
  })

  if (studentQ.isError) {
    const notFound = studentQ.error instanceof ApiError && studentQ.error.status === 404
    return <Text c="dimmed">
      {notFound ? 'Could not load this student.' : friendlyMessage(studentQ.error)} <Link to="/students">Back to the list</Link>.
    </Text>
  }
  if (!studentQ.data) return <Text c="dimmed">Loading student…</Text>

  const detail = studentQ.data
  const e = detail.enrollment
  // Show each reversal next to its payment, not just a REVERSED badge.
  const reversalOf: Record<string, Reversal> =
    Object.fromEntries(detail.reversals.map(r => [r.paymentId, r]))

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
        <NumberInput label="Amount (whole Taka)" min={1} decimalScale={0} allowDecimal={false}
          value={form.amount ?? 0} onChange={v => setForm({ ...form, amount: v })} />
        <TextInput type="datetime-local" label="Received at (optional, Dhaka time)"
          value={form.receivedAt ?? ''} onChange={ev => setForm({ ...form, receivedAt: ev.target.value })} />
        <Button loading={pay.isPending} disabled={!branch || e.due <= 0 || !form.amount}
          onClick={() => {
            paymentKey.current ??= newIdempotencyKey()
            pay.mutateGuarded({ amount: Number(form.amount), receivedAt: dhakaLocalToUtc(form.receivedAt) })
          }}>Take money</Button>
      </Group>
    </Paper>

    <Title order={5} mb="sm">Payments &amp; reversals</Title>
    <TextInput mb="sm" label="Reason for the next reversal (required)"
      placeholder="e.g. Wrong student / wrong amount"
      value={form.reason ?? ''} onChange={ev => setForm({ ...form, reason: ev.target.value })} />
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
                {!p.isReversed && <Button size="xs" variant="light" color="red" loading={reverse.isPending}
                  disabled={!form.reason?.trim()} onClick={() => reverse.mutateGuarded(p.id)}>Reverse</Button>}
              </Group>
            </Table.Td>
          </Table.Tr>
        ))}</Table.Tbody>
      </ScrollTable>
    </Paper>
  </>
}
