import { Fragment, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import {
  Badge, Button, Divider, Grid, Group, NumberInput, Paper, SimpleGrid, Table, Text, TextInput, Title,
} from '@mantine/core'
import { IconArrowLeft, IconCash, IconDiscount2, IconPrinter, IconReceipt, IconWallet } from '@tabler/icons-react'
import { ApiError, apiFetch, bdTime, friendlyMessage, money, newIdempotencyKey } from '../../lib/api'
import { dhakaLocalToUtc } from '../../lib/time'
import { useLedger } from '../../context/LedgerContext'
import { queryKeys, useBranches, useStudent } from '../../hooks/queries'
import { useGuardedMutation } from '../../hooks/useGuardedMutation'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'
import PageHeader from '../../components/PageHeader'
import StatCard from '../../components/StatCard'
import CourseBreakdown from '../../components/CourseBreakdown'
import type { Payment, Reversal } from '../../lib/types'

interface PaymentForm {
  amount?: number | string
  receivedAt?: string
}

export default function StudentDetailsPage() {
  const { studentId = '' } = useParams<{ studentId: string }>()
  const { branch, setErr, setNotice } = useLedger()
  const [paymentsPage, setPaymentsPage] = useState(1)
  const studentQ = useStudent(studentId, paymentsPage, 10)
  const branchesQ = useBranches()
  const qc = useQueryClient()
  const [form, setForm] = useState<PaymentForm>({})
  const [lastPayment, setLastPayment] = useState<Payment | null>(null)
  const [reverseDraft, setReverseDraft] = useState<{ paymentId: string; reason: string } | null>(null)
  // One key per logical payment attempt: a retry after a timeout cannot double-charge.
  const paymentKey = useRef<string | null>(null)

  const refresh = () => {
    void qc.invalidateQueries({ queryKey: queryKeys.studentBase(studentId) })
    void qc.invalidateQueries({ queryKey: queryKeys.studentsAll })
  }

  const pay = useGuardedMutation<Payment, { amount: number; receivedAt?: string }>({
    mutationFn: body => apiFetch<Payment>(`/students/${studentQ.data?.enrollment.id}/payments`, {
      method: 'POST', branchId: branch?.id, idempotencyKey: paymentKey.current ?? undefined, body
    }),
    onSuccess: payment => {
      paymentKey.current = null
      setForm({})
      setPaymentsPage(1)
      setLastPayment(payment)
      setNotice('Payment recorded.')
      refresh()
    },
    onError: e => {
      // A definitive 4xx means the server recorded nothing, so the next attempt
      // (possibly edited) is a new intent and gets a fresh key. Network/5xx
      // failures stay ambiguous and keep the key, so a retry replays the
      // original payment instead of double-charging.
      if (e instanceof ApiError && e.status !== undefined && e.status < 500) paymentKey.current = null
      setErr(friendlyMessage(e))
    },
  })

  const reverse = useGuardedMutation<Reversal, { paymentId: string; reason: string }>({
    mutationFn: ({ paymentId, reason }) => apiFetch<Reversal>(`/payments/${paymentId}/reversal`, {
      method: 'POST', body: { reason }
    }),
    onSuccess: () => { setReverseDraft(null); setNotice('Payment reversed.'); refresh() },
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
  const paymentsTotal = detail.paymentsTotal
  const paymentsPageCount = Math.max(1, Math.ceil(paymentsTotal / 10))
  // Show each reversal next to its payment, not just a REVERSED badge.
  const reversalOf: Record<string, Reversal> = Object.fromEntries(detail.reversals.map(r => [r.paymentId, r]))
  const branchLabel = (id: string): string => {
    const b = (branchesQ.data ?? []).find(x => x.id === id)
    return b ? `${b.code} - ${b.name}` : id
  }

  return <>
    <PageHeader
      title={<Group gap="sm"><Button component={Link} to="/students" variant="subtle" size="compact-sm"
        leftSection={<IconArrowLeft size={15} />}>Back</Button>{e.studentName}</Group>}
      subtitle={`${e.mobile} · ${e.programName}`}>
      <Badge size="lg" color={e.due > 0 ? 'orange' : 'green'}>Due {money(e.due)}</Badge>
    </PageHeader>

    <Grid gutter="lg">
      <Grid.Col span={{ base: 12, lg: 7 }}>
        <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
          <StatCard label="Payable" value={money(e.totalPayable)} icon={<IconWallet size={20} />} />
          <StatCard label="Collected" value={money(e.totalPaid)} color="teal" icon={<IconCash size={20} />} />
          <StatCard label="Discount" value={money(e.discountAmount)} hint={`${e.discountPercent}%`} color="orange" icon={<IconDiscount2 size={20} />} />
        </SimpleGrid>

        {lastPayment && <Paper p="md" mb="md" style={{ borderLeft: '4px solid var(--mantine-color-teal-6)' }}>
          <Group justify="space-between">
            <div>
              <Text fw={600}>Payment recorded · <span className="mono">{lastPayment.receiptNo}</span></Text>
              <Text size="sm" c="dimmed">{money(lastPayment.amount)} · {bdTime(lastPayment.receivedAt)} (Dhaka)</Text>
            </div>
            <Group>
              <Button component={Link} to={`/receipts/${lastPayment.receiptNo}`} leftSection={<IconPrinter size={15} />}>Print receipt</Button>
              <Button variant="subtle" onClick={() => setLastPayment(null)}>Dismiss</Button>
            </Group>
          </Group>
        </Paper>}

        <Paper p="lg" mb="md">
          <Title order={5} mb="md">Take money</Title>
          <form onSubmit={ev => {
            ev.preventDefault()
            if (!branch || e.due <= 0 || !form.amount) return
            paymentKey.current ??= newIdempotencyKey()
            pay.mutateGuarded({ amount: Number(form.amount), receivedAt: dhakaLocalToUtc(form.receivedAt) })
          }}>
            <Group align="flex-end">
              <NumberInput label="Amount (whole Taka)" min={1} decimalScale={0} allowDecimal={false}
                value={form.amount ?? 0} onChange={v => setForm({ ...form, amount: v })} />
              <TextInput type="datetime-local" label="Received at (optional, Dhaka time)"
                value={form.receivedAt ?? ''} onChange={ev => setForm({ ...form, receivedAt: ev.target.value })} />
              <Button type="submit" loading={pay.isPending} disabled={!branch || e.due <= 0 || !form.amount}>Take money</Button>
              <Button type="button" variant="light" disabled={e.due <= 0}
                onClick={() => setForm({ ...form, amount: e.due })}>Pay full due ({money(e.due)})</Button>
            </Group>
          </form>
        </Paper>

        <Paper p="lg">
          <Group justify="space-between" mb="xs">
            <Title order={5}>Payments &amp; reversals</Title>
          </Group>
          <ScrollTable striped>
            <Table.Thead><Table.Tr>
              <Table.Th>Receipt</Table.Th><Table.Th>Branch</Table.Th><Table.Th ta="right">Amount</Table.Th>
              <Table.Th>Received (Dhaka)</Table.Th><Table.Th>Status</Table.Th><Table.Th />
            </Table.Tr></Table.Thead>
            <Table.Tbody>{detail.payments.map(p => (
            <Fragment key={p.id}>
              <Table.Tr>
                <Table.Td className="mono">{p.receiptNo}</Table.Td><Table.Td>{branchLabel(p.branchId)}</Table.Td>
                <Table.Td ta="right" className="num">{money(p.amount)}</Table.Td>
                <Table.Td>{bdTime(p.receivedAt)}</Table.Td>
                <Table.Td>
                  <Badge color={p.isReversed ? 'gray' : 'green'}>{p.isReversed ? 'REVERSED' : 'ACTIVE'}</Badge>
                  {p.isReversed && reversalOf[p.id] && <Text size="xs" c="dimmed" mt={4}>
                    {bdTime(reversalOf[p.id].reversedAt)} · {reversalOf[p.id].reason}
                  </Text>}
                </Table.Td>
                <Table.Td>
                  <Group gap="xs" wrap="nowrap">
                    <Button component={Link} to={`/receipts/${p.receiptNo}`} size="xs" variant="subtle">Print</Button>
                    {!p.isReversed && reverseDraft?.paymentId !== p.id &&
                      <Button size="xs" variant="light" color="red"
                        onClick={() => setReverseDraft({ paymentId: p.id, reason: '' })}>Reverse</Button>}
                  </Group>
                </Table.Td>
              </Table.Tr>
              {reverseDraft?.paymentId === p.id && (
                <Table.Tr>
                  <Table.Td colSpan={6}>
                    <Paper p="md" withBorder radius="md">
                      <Text fw={600}>Reverse receipt {p.receiptNo}?</Text>
                      <Text size="sm">Amount {money(p.amount)} · Original branch {branchLabel(p.branchId)}</Text>
                      <Text size="sm" c="red" fw={500}>
                        This cannot be undone. The payment stays in the ledger, marked as reversed.
                      </Text>
                      <TextInput mt="sm" label="Reason for reversal (required)"
                        placeholder="e.g. Wrong student / wrong amount"
                        value={reverseDraft.reason}
                        onChange={ev => setReverseDraft({ ...reverseDraft, reason: ev.target.value })} />
                      <Group mt="sm">
                        <Button color="red" loading={reverse.isPending}
                          disabled={reverseDraft.reason.trim().length < 2}
                          onClick={() => reverse.mutateGuarded({ paymentId: p.id, reason: reverseDraft.reason })}>
                          Confirm reversal
                        </Button>
                        <Button variant="subtle" onClick={() => setReverseDraft(null)}>Cancel</Button>
                      </Group>
                    </Paper>
                  </Table.Td>
                </Table.Tr>
              )}
            </Fragment>
          ))}
          </Table.Tbody>
          </ScrollTable>
          <Pager page={paymentsPage} pageCount={paymentsPageCount} total={paymentsTotal}
            from={paymentsTotal ? (paymentsPage - 1) * 10 + 1 : 0}
            to={Math.min(paymentsPage * 10, paymentsTotal)} setPage={setPaymentsPage} />
        </Paper>
      </Grid.Col>

      <Grid.Col span={{ base: 12, lg: 5 }}>
        <Paper p="lg">
          <Group justify="space-between" mb="xs">
            <Title order={5}>Course-wise breakdown</Title>
            <IconReceipt size={18} color="var(--mantine-color-dimmed)" />
          </Group>
          <CourseBreakdown courses={e.courses} totalFee={e.totalFee} discountPercent={e.discountPercent}
            discountAmount={e.discountAmount} totalPayable={e.totalPayable} />
          <Divider my="md" />
          <Text size="xs" c="dimmed">Admitted {bdTime(e.createdAt)} (Dhaka) · enrollment <span className="mono">{e.id}</span></Text>
        </Paper>
      </Grid.Col>
    </Grid>
  </>
}
