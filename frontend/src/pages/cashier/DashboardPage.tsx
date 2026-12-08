import { Link } from 'react-router-dom'
import { Alert, Button, Group, Paper, SimpleGrid, Table, Text, Title } from '@mantine/core'
import { IconArrowDownRight, IconArrowUpRight, IconCash, IconPlus, IconReceipt } from '@tabler/icons-react'
import { bdTime, friendlyMessage, money } from '../../lib/api'
import { dhakaToday } from '../../lib/time'
import { useLedger } from '../../context/LedgerContext'
import { useCollection } from '../../hooks/queries'
import PageHeader from '../../components/PageHeader'
import StatCard from '../../components/StatCard'
import EmptyState from '../../components/EmptyState'
import ScrollTable from '../../components/ScrollTable'

/** The cashier's own branch for today. Cross-branch totals are admin-only. */
export default function DashboardPage() {
  const { branch } = useLedger()
  const today = dhakaToday()
  const collectionQ = useCollection(branch?.id, today, !!branch, {
    paymentsPage: 1, paymentsPageSize: 5, reversalsPage: 1, reversalsPageSize: 5,
  })
  const report = collectionQ.data

  if (!branch) {
    return <>
      <PageHeader title="Dashboard" subtitle="Your branch at a glance." />
      <Paper p="lg"><EmptyState icon={<IconCash size={22} />} title="Select a branch"
        description="Pick your branch in the header to see today's numbers." /></Paper>
    </>
  }

  return <>
    <PageHeader title="Dashboard" subtitle={`${branch.code} - ${branch.name} · ${today} (Dhaka)`}>
      <Button component={Link} to="/" leftSection={<IconPlus size={16} />}>New admission</Button>
      <Button component={Link} to="/collection" variant="light">Full report</Button>
    </PageHeader>

    {collectionQ.isError && <Alert color="red" mb="md">{friendlyMessage(collectionQ.error)}</Alert>}

    <SimpleGrid cols={{ base: 1, sm: 3 }} mb="lg">
      <StatCard label="Collected today" value={money(report?.totalCollected ?? 0)} color="teal" icon={<IconArrowUpRight size={20} />} />
      <StatCard label="Reversed today" value={money(report?.totalReversed ?? 0)} color="red" icon={<IconArrowDownRight size={20} />} />
      <StatCard label="Net today" value={money(report?.net ?? 0)} color="indigo" icon={<IconCash size={20} />} />
    </SimpleGrid>

    <Paper p="lg">
      <Group justify="space-between" mb="sm">
        <Title order={5}>Latest payments today</Title>
        <Text size="sm" c="dimmed">{report?.paymentTotal ?? 0} payment{(report?.paymentTotal ?? 0) === 1 ? '' : 's'}</Text>
      </Group>
      {report && report.payments.length === 0
        ? <EmptyState icon={<IconReceipt size={22} />} title="No payments yet today"
            description="Payments taken at this branch will appear here." />
        : <ScrollTable>
            <Table.Thead><Table.Tr>
              <Table.Th>Receipt</Table.Th><Table.Th>Student</Table.Th>
              <Table.Th ta="right">Amount</Table.Th><Table.Th>Received</Table.Th>
            </Table.Tr></Table.Thead>
            <Table.Tbody>{(report?.payments ?? []).map(p => (
              <Table.Tr key={p.receiptNo}>
                <Table.Td><Link className="mono" to={`/receipts/${p.receiptNo}`}>{p.receiptNo}</Link></Table.Td>
                <Table.Td>{p.studentName}</Table.Td>
                <Table.Td ta="right" className="num">{money(p.amount)}</Table.Td>
                <Table.Td>{bdTime(p.receivedAt)}</Table.Td>
              </Table.Tr>
            ))}</Table.Tbody>
          </ScrollTable>}
    </Paper>
  </>
}
