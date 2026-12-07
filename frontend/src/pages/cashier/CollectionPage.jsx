import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Button, Divider, Group, Paper, Table, Text, TextInput, Title } from '@mantine/core'
import ScrollTable from '../../components/ScrollTable.jsx'
import { apiFetch, bdTime, money } from '../../lib/api.js'
import { dhakaToday } from '../../lib/time.js'
import { useLedger } from '../../context/LedgerContext.jsx'

export default function CollectionPage() {
  const { branch, run, busy } = useLedger()
  const [date, setDate] = useState(dhakaToday())
  const [collection, setCollection] = useState(null)
  const [dueReport, setDueReport] = useState(null)
  const [reprint, setReprint] = useState('')

  async function loadCollection() {
    if (!branch) return
    await run(async () => {
      setCollection(await apiFetch(`/branches/${branch.id}/collections?date=${date}`))
    })
  }
  async function loadDues() {
    if (!branch) return
    await run(async () => { setDueReport(await apiFetch(`/branches/${branch.id}/dues`)) })
  }

  return <>
    <Group mb="md">
      <TextInput type="date" label="Collection date (Dhaka day)" value={date}
        onChange={e => setDate(e.target.value)} />
      <Button mt="sm" loading={busy} disabled={!branch} onClick={loadCollection}>Load report</Button>
      <Button mt="sm" variant="light" disabled={!branch} onClick={loadDues}>Branch dues</Button>
      <TextInput label="Reprint receipt" placeholder="10-digit receipt no" value={reprint}
        onChange={e => setReprint(e.target.value)} />
      <Button mt="sm" variant="subtle" component={Link} to={`/receipts/${reprint.trim()}`}
        disabled={!reprint.trim()}>Open receipt</Button>
    </Group>

    {collection && <Paper p="md" withBorder radius="md" mb="md">
      <Title order={4}>{collection.date} · {collection.timeZone}</Title>
      <Text>Collected {money(collection.totalCollected)} · Reversed {money(collection.totalReversed)} · Net {money(collection.net)}</Text>
      <Divider my="sm" />
      <ScrollTable><Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Received</Table.Th></Table.Tr></Table.Thead>
        <Table.Tbody>{collection.payments.map(p => <Table.Tr key={p.receiptNo}>
          <Table.Td><Link to={`/receipts/${p.receiptNo}`}>{p.receiptNo}</Link></Table.Td><Table.Td>{p.studentName}</Table.Td>
          <Table.Td>{money(p.amount)}</Table.Td><Table.Td>{bdTime(p.receivedAt)}</Table.Td>
        </Table.Tr>)}</Table.Tbody></ScrollTable>
      {collection.reversals.length > 0 && <>
        <Divider my="sm" label="Reversed on this day" labelPosition="left" />
        <ScrollTable><Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Reversed</Table.Th><Table.Th>Reason</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{collection.reversals.map(r => <Table.Tr key={r.receiptNo}>
            <Table.Td><Link to={`/receipts/${r.receiptNo}`}>{r.receiptNo}</Link></Table.Td><Table.Td>{r.studentName}</Table.Td><Table.Td>-{money(r.amount)}</Table.Td>
            <Table.Td>{bdTime(r.reversedAt)}</Table.Td><Table.Td>{r.reason}</Table.Td>
          </Table.Tr>)}</Table.Tbody></ScrollTable>
      </>}
    </Paper>}

    {dueReport && <Paper p="md" withBorder radius="md">
      <Title order={4}>Due by program · total {money(dueReport.totalDue)}</Title>
      {dueReport.byProgram.map(p => <Text key={p.programId}>{p.programName}: {money(p.due)} ({p.students} students)</Text>)}
    </Paper>}
  </>
}
