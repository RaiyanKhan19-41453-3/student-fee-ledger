import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Alert, Button, Divider, Group, Paper, Table, Text, TextInput, Title } from '@mantine/core'
import { friendlyMessage, money, bdTime } from '../../lib/api'
import { dhakaToday } from '../../lib/time'
import { useLedger } from '../../context/LedgerContext'
import { useCollection, useDues } from '../../hooks/queries'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'
import { usePaged } from '../../hooks/usePaged'

export default function CollectionPage() {
  const { branch } = useLedger()
  const [date, setDate] = useState(dhakaToday())
  const [loaded, setLoaded] = useState(false)
  const [duesLoaded, setDuesLoaded] = useState(false)
  const [reprint, setReprint] = useState('')

  const collectionQ = useCollection(branch?.id, date, loaded)
  const duesQ = useDues(branch?.id, duesLoaded)
  const collection = collectionQ.data
  const dueReport = duesQ.data
  const paymentsPage = usePaged(collection?.payments ?? [], 20)
  const reversalsPage = usePaged(collection?.reversals ?? [], 20)
  const navigate = useNavigate()

  const loadCollection = () => {
    if (!branch) return
    if (loaded) void collectionQ.refetch()
    else setLoaded(true)
  }
  const loadDues = () => {
    if (!branch) return
    if (duesLoaded) void duesQ.refetch()
    else setDuesLoaded(true)
  }

  return <>
    <Group mb="md" align="flex-end">
      <TextInput type="date" label="Collection date (Dhaka day)" value={date}
        onChange={e => setDate(e.target.value)} />
      <Button loading={collectionQ.isFetching} disabled={!branch} onClick={loadCollection}>Load report</Button>
      <Button variant="light" disabled={!branch} onClick={loadDues}>Branch dues</Button>
      <TextInput label="Reprint receipt" placeholder="10-digit receipt no" value={reprint}
        onChange={e => setReprint(e.target.value)}
        onKeyDown={e => { if (e.key === 'Enter' && reprint.trim()) navigate(`/receipts/${reprint.trim()}`) }} />
      <Button variant="subtle" component={Link} to={`/receipts/${reprint.trim()}`}
        disabled={!reprint.trim()}>Open receipt</Button>
    </Group>

    {collectionQ.isError && <Alert color="red" mb="md">{friendlyMessage(collectionQ.error)}</Alert>}
    {duesQ.isError && <Alert color="red" mb="md">{friendlyMessage(duesQ.error)}</Alert>}

    {collection && <Paper p="md" withBorder radius="md" mb="md">
      <Title order={4}>{collection.date} · {collection.timeZone}</Title>
      <Text>Collected {money(collection.totalCollected)} · Reversed {money(collection.totalReversed)} · Net {money(collection.net)}</Text>
      <Divider my="sm" />
      <ScrollTable>
        <Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Received</Table.Th></Table.Tr></Table.Thead>
        <Table.Tbody>{paymentsPage.items.map(p => <Table.Tr key={p.receiptNo}>
          <Table.Td><Link to={`/receipts/${p.receiptNo}`}>{p.receiptNo}</Link></Table.Td><Table.Td>{p.studentName}</Table.Td>
          <Table.Td>{money(p.amount)}</Table.Td><Table.Td>{bdTime(p.receivedAt)}</Table.Td>
        </Table.Tr>)}</Table.Tbody>
      </ScrollTable>
      <Pager {...paymentsPage} />
      {collection.reversals.length > 0 && <>
        <Divider my="sm" label="Reversed on this day" labelPosition="left" />
        <ScrollTable>
          <Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Reversed</Table.Th><Table.Th>Reason</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{reversalsPage.items.map(r => <Table.Tr key={r.receiptNo}>
            <Table.Td><Link to={`/receipts/${r.receiptNo}`}>{r.receiptNo}</Link></Table.Td><Table.Td>{r.studentName}</Table.Td>
            <Table.Td>-{money(r.amount)}</Table.Td><Table.Td>{bdTime(r.reversedAt)}</Table.Td><Table.Td>{r.reason}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </ScrollTable>
        <Pager {...reversalsPage} />
      </>}
    </Paper>}

    {dueReport && <Paper p="md" withBorder radius="md">
      <Title order={4}>Due by program · total {money(dueReport.totalDue)}</Title>
      {dueReport.byProgram.map(p => <Text key={p.programId}>{p.programName}: {money(p.due)} ({p.students} students)</Text>)}
    </Paper>}
  </>
}
