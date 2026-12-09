import type { ReactNode } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Alert, Badge, Button, Group, Paper, Text, ThemeIcon, Title } from '@mantine/core'
import { IconArrowLeft, IconPrinter, IconReceipt } from '@tabler/icons-react'
import { ApiError, bdTime, friendlyMessage, money } from '../../lib/api'
import { useReceipt } from '../../hooks/queries'

function Row({ label, children }: { label: string; children: ReactNode }) {
  return <Group justify="space-between" wrap="nowrap">
    <Text size="sm" c="dimmed">{label}</Text>
    <Text size="sm" ta="right">{children}</Text>
  </Group>
}

/** Printable customer receipt + reprint by receipt number (bonus, read-only). */
export default function ReceiptPage() {
  const { receiptNo } = useParams<{ receiptNo: string }>()
  const receiptQ = useReceipt(receiptNo)

  if (receiptQ.isError) {
    const notFound = receiptQ.error instanceof ApiError && receiptQ.error.status === 404
    return <Text c="dimmed">{notFound ? 'Receipt not found.' : friendlyMessage(receiptQ.error)} <Link to="/">Go to admission</Link>.</Text>
  }
  if (!receiptQ.data) return <Text c="dimmed">Loading receipt…</Text>

  const r = receiptQ.data
  return <>
    <Group className="no-print" mb="md">
      <Button onClick={() => window.print()} leftSection={<IconPrinter size={16} />}>Print receipt</Button>
      <Button component={Link} to={`/students/${r.enrollmentId}`} variant="light" leftSection={<IconArrowLeft size={16} />}>
        Back to student
      </Button>
    </Group>

    <Paper className="receipt-print-area receipt-card" p="xl">
      <div className="receipt-head">
        <ThemeIcon size={44} radius="xl" variant="light" mx="auto"><IconReceipt size={22} /></ThemeIcon>
        <Title order={4} mt="xs">Student Fee &amp; Due Ledger</Title>
        <Text size="sm" c="dimmed">{r.branchName} · Branch {r.branchCode}</Text>
      </div>
      <div className="receipt-divider" />

      <Row label="Receipt no"><span className="mono" style={{ fontWeight: 700 }}>{r.receiptNo}</span></Row>
      <Row label="Date (Dhaka)">{bdTime(r.receivedAt)}</Row>
      <Row label="Student">{r.studentName}</Row>
      <Row label="Mobile">{r.mobile}</Row>
      <Row label="Program">{r.programName}</Row>

      <div className="receipt-divider" />
      <Group justify="space-between">
        <Text fw={600}>Amount paid</Text>
        <Text fw={700} size="xl" className="num">{money(r.amount)}</Text>
      </Group>
      <Group justify="space-between" mt={6}>
        <Text size="sm" c="dimmed">Status</Text>
        {r.isReversed ? <Badge color="red">REVERSED</Badge> : <Badge color="green">ACTIVE</Badge>}
      </Group>

      {r.isReversed && <Alert color="red" variant="light" mt="md" title="This payment was reversed">
        <Text size="sm">{bdTime(r.reversedAt)} · {r.reversalReason}</Text>
      </Alert>}

      <div className="receipt-divider" />
      <Text size="xs" c="dimmed" ta="center">Computer-generated receipt. Keep it for your records.</Text>
    </Paper>
  </>
}
