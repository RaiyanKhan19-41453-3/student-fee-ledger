import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Alert, Button, Group, Paper, SimpleGrid, Table, Text, TextInput, Title } from '@mantine/core'
import { IconArrowDownRight, IconArrowUpRight, IconCash, IconChartPie, IconSearch } from '@tabler/icons-react'
import { bdTime, friendlyMessage, money } from '../../lib/api'
import { dhakaToday } from '../../lib/time'
import { useLedger } from '../../context/LedgerContext'
import { useCollection, useDues } from '../../hooks/queries'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'
import PageHeader from '../../components/PageHeader'
import StatCard from '../../components/StatCard'

const PAGE_SIZE = 20

export default function CollectionPage() {
  const { branch } = useLedger()
  const navigate = useNavigate()
  const [date, setDate] = useState(dhakaToday())
  // The report is the point of the page: load it as soon as a branch is known.
  const [loaded, setLoaded] = useState(true)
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
    <PageHeader title="Daily collection" subtitle="Reconcile a branch's day: payments, reversals and net." />

    <Paper p="md" mb="md">
      <Group align="flex-end">
        <TextInput type="date" label="Collection date (Dhaka day)" value={date}
          onChange={e => { setDate(e.target.value); setPaymentsPage(1); setReversalsPage(1) }} />
        <Button loading={collectionQ.isFetching} disabled={!branch}
          onClick={() => { if (loaded) void collectionQ.refetch(); else setLoaded(true) }}>Load report</Button>
        <Button variant="light" disabled={!branch}
          onClick={() => { if (duesLoaded) void duesQ.refetch(); else setDuesLoaded(true) }}>Branch dues</Button>
        <TextInput label="Reprint receipt" placeholder="10-digit receipt no" value={reprint}
          leftSection={<IconSearch size={15} />}
          onChange={e => setReprint(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter' && reprint.trim()) navigate(`/receipts/${reprint.trim()}`) }} />
        <Button variant="subtle" component={Link} to={`/receipts/${reprint.trim()}`}
          disabled={!reprint.trim()}>Open receipt</Button>
      </Group>
    </Paper>

    {collectionQ.isError && <Alert color="red" mb="md">{friendlyMessage(collectionQ.error)}</Alert>}
    {duesQ.isError && <Alert color="red" mb="md">{friendlyMessage(duesQ.error)}</Alert>}

    {collection && <>
      <Group justify="space-between" mb="sm">
        <Title order={4}>{collection.date}</Title>
        <Text size="sm" c="dimmed">{collection.timeZone}</Text>
      </Group>
      <SimpleGrid cols={{ base: 1, sm: 3 }} mb="md">
        <StatCard label="Collected" value={money(collection.totalCollected)} color="teal" icon={<IconArrowUpRight size={20} />} />
        <StatCard label="Reversed" value={money(collection.totalReversed)} color="red" icon={<IconArrowDownRight size={20} />} />
        <StatCard label="Net" value={money(collection.net)} color="indigo" icon={<IconCash size={20} />} />
      </SimpleGrid>

      <Paper p="lg" mb="md">
        <Title order={5} mb="sm">Payments</Title>
        <ScrollTable>
          <Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th ta="right">Amount</Table.Th><Table.Th>Received</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{collection.payments.map(p => <Table.Tr key={p.receiptNo}>
            <Table.Td><Link className="mono" to={`/receipts/${p.receiptNo}`}>{p.receiptNo}</Link></Table.Td>
            <Table.Td>{p.studentName}</Table.Td>
            <Table.Td ta="right" className="num">{money(p.amount)}</Table.Td><Table.Td>{bdTime(p.receivedAt)}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </ScrollTable>
        <Pager {...pageProps(paymentsPage, payTotal, setPaymentsPage)} />
      </Paper>

      {revTotal > 0 && <Paper p="lg" mb="md">
        <Title order={5} mb="sm">Reversed on this day</Title>
        <ScrollTable>
          <Table.Thead><Table.Tr><Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th><Table.Th ta="right">Amount</Table.Th><Table.Th>Reversed</Table.Th><Table.Th>Reason</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{collection.reversals.map(r => <Table.Tr key={r.receiptNo}>
            <Table.Td><Link className="mono" to={`/receipts/${r.receiptNo}`}>{r.receiptNo}</Link></Table.Td>
            <Table.Td>{r.studentName}</Table.Td>
            <Table.Td ta="right" className="num">-{money(r.amount)}</Table.Td>
            <Table.Td>{bdTime(r.reversedAt)}</Table.Td><Table.Td>{r.reason}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </ScrollTable>
        <Pager {...pageProps(reversalsPage, revTotal, setReversalsPage)} />
      </Paper>}
    </>}

    {dueReport && <Paper p="lg">
      <Group justify="space-between" mb="sm">
        <Title order={4}>Due by program</Title>
        <Text fw={700} className="num">Total {money(dueReport.totalDue)}</Text>
      </Group>
      {dueReport.byProgram.length === 0 && <Text c="dimmed" size="sm">No enrollments at this branch.</Text>}
      {dueReport.byProgram.map(p => <Group key={p.programId} justify="space-between" py={4}>
        <Group gap="xs"><IconChartPie size={15} color="var(--mantine-color-dimmed)" /><Text>{p.programName}</Text></Group>
        <Text size="sm" c="dimmed">{p.enrollments} admissions · <span className="num">{money(p.due)}</span></Text>
      </Group>)}
    </Paper>}
  </>
}
