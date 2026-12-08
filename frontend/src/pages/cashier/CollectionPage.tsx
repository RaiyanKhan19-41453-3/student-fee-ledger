import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Alert, Button, Divider, Group, Paper, Table, Text, TextInput, Title } from '@mantine/core'
import { bdTime, friendlyMessage, money } from '../../lib/api'
import { dhakaToday } from '../../lib/time'
import { useLedger } from '../../context/LedgerContext'
import { useCollection, useDues } from '../../hooks/queries'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'

const PAGE_SIZE = 20

export default function CollectionPage() {
  const { branch } = useLedger()
  const navigate = useNavigate()
  const [date, setDate] = useState(dhakaToday())
  const [loaded, setLoaded] = useState(false)
  const [duesLoaded, setDuesLoaded] = useState(false)
  const [reprint, setReprint] = useState('')
  const [paymentsPage, setPaymentsPage] = useState(1)
  const [reversalsPage, setReversalsPage] = useState(1)

  const collectionQ = useCollection(branch?.id, date, loaded, {
    paymentsPage, paymentsPageSize: PAGE_SIZE,
    reversalsPage, reversalsPageSize: PAGE_SIZE,
  })
  const duesQ = useDues(branch?.id, duesLoaded)
  const collection = collectionQ.data
  const dueReport = duesQ.data

  const payTotal = collection?.paymentTotal ?? 0
  const revTotal = collection?.reversalTotal ?? 0
  const pageProps = (page: number, total: number, setPage: (p: number) => void) => ({
    page, total, setPage,
    pageCount: Math.max(1, Math.ceil(total / PAGE_SIZE)),
    from: total ? (page - 1) * PAGE_SIZE + 1 : 0,
    to: Math.min(page * PAGE_SIZE, total),
  })

  return <>
    <Group mb="md" align="flex-end">
      <TextInput type="date" label="Collection date (Dhaka day)" value={date}
        onChange={e => { setDate(e.target.value); setPaymentsPage(1); setReversalsPage(1) }} />
      <Button loading={collectionQ.isFetching} disabled={!branch}
        onClick={() => { if (loaded) void collectionQ.refetch(); else setLoaded(true) }}>Load report</Button>
      <Button variant="light" disabled={!branch}
        onClick={() => { if (duesLoaded) void duesQ.refetch(); else setDuesLoaded(true) }}>Branch dues</Button>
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
        <Table.Tbody>{collection.payments.map(p => <Table.Tr key={p.receiptNo}>
          <Table.Td><Link to={`/receipts/${p.receiptNo}`}>{p.receiptNo}</Link></Table.Td><Table.Td>{p.studentName}</Table.Td>
          <Table.Td>{money(p.amount)}</Table.Td><Table.Td>{bdTime(p.receivedAt)}</Table.Td>
        </Table.Tr>)}</Table.Tbody>
      </ScrollTable>
      <Pager {...pageProps(paymentsPage, payTotal, setPaymentsPage)} />

      {revTotal > 0 && <>
        <Divider my="sm" label="Reversed on this day" labelPosition="left" />
        <ScrollTable>
          <Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th>Amount</Table.Th><Table.Th>Reversed</Table.Th><Table.Th>Reason</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{collection.reversals.map(r => <Table.Tr key={r.receiptNo}>
            <Table.Td><Link to={`/receipts/${r.receiptNo}`}>{r.receiptNo}</Link></Table.Td><Table.Td>{r.studentName}</Table.Td>
            <Table.Td>-{money(r.amount)}</Table.Td><Table.Td>{bdTime(r.reversedAt)}</Table.Td><Table.Td>{r.reason}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </ScrollTable>
        <Pager {...pageProps(reversalsPage, revTotal, setReversalsPage)} />
      </>}
    </Paper>}

    {dueReport && <Paper p="md" withBorder radius="md">
      <Title order={4}>Due by program · total {money(dueReport.totalDue)}</Title>
      {dueReport.byProgram.map(p => <Text key={p.programId}>{p.programName}: {money(p.due)} ({p.students} students)</Text>)}
    </Paper>}
  </>
}
