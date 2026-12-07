import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Badge, Button, Divider, Group, Paper, Table, Text, Title } from '@mantine/core'
import { apiFetch, bdTime, friendlyMessage, money } from '../../lib/api.js'
import { useLedger } from '../../context/LedgerContext.jsx'

/** Printable customer receipt + reprint by receipt number (bonus, read-only). */
export default function ReceiptPage() {
  const { receiptNo } = useParams()
  const { setErr } = useLedger()
  const [receipt, setReceipt] = useState(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    apiFetch(`/receipts/${encodeURIComponent(receiptNo)}`)
      .then(setReceipt)
      .catch(e => { setFailed(true); setErr(friendlyMessage(e)) })
  }, [receiptNo, setErr])

  if (failed) return <Text c="dimmed">Receipt not found. <Link to="/">Back to the dashboard</Link>.</Text>
  if (!receipt) return <Text c="dimmed">Loading receipt…</Text>

  const r = receipt
  return <>
    <Group className="no-print" mb="md">
      <Button onClick={() => window.print()}>Print receipt</Button>
      <Button component={Link} to={`/students/${r.enrollmentId}`} variant="light">Back to student</Button>
    </Group>

    <Paper className="receipt-print-area" p="lg" withBorder radius="md" maw={520} mx="auto">
      <Title order={4} ta="center">Student Fee &amp; Due Ledger</Title>
      <Text ta="center" size="sm" c="dimmed">{r.branchName} · branch {r.branchCode}</Text>
      <Divider my="sm" />
      <Table withRowBorders={false} verticalSpacing={4}>
        <Table.Tbody>
          <Table.Tr><Table.Td c="dimmed">Receipt no</Table.Td><Table.Td fw={700}>{r.receiptNo}</Table.Td></Table.Tr>
          <Table.Tr><Table.Td c="dimmed">Date (Dhaka)</Table.Td><Table.Td>{bdTime(r.receivedAt)}</Table.Td></Table.Tr>
          <Table.Tr><Table.Td c="dimmed">Student</Table.Td><Table.Td>{r.studentName}</Table.Td></Table.Tr>
          <Table.Tr><Table.Td c="dimmed">Mobile</Table.Td><Table.Td>{r.mobile}</Table.Td></Table.Tr>
          <Table.Tr><Table.Td c="dimmed">Program</Table.Td><Table.Td>{r.programName}</Table.Td></Table.Tr>
          <Table.Tr><Table.Td c="dimmed">Amount</Table.Td><Table.Td fw={700}>{money(r.amount)}</Table.Td></Table.Tr>
          <Table.Tr><Table.Td c="dimmed">Status</Table.Td><Table.Td>
            {r.isReversed ? <Badge color="red">REVERSED</Badge> : <Badge color="green">ACTIVE</Badge>}
          </Table.Td></Table.Tr>
          {r.isReversed && <>
            <Table.Tr><Table.Td c="dimmed">Reversed at</Table.Td><Table.Td>{bdTime(r.reversedAt)}</Table.Td></Table.Tr>
            <Table.Tr><Table.Td c="dimmed">Reason</Table.Td><Table.Td>{r.reversalReason}</Table.Td></Table.Tr>
          </>}
        </Table.Tbody>
      </Table>
      <Divider my="sm" />
      <Text size="xs" c="dimmed" ta="center">Computer-generated receipt. Keep it for your records.</Text>
    </Paper>
  </>
}
