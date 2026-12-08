import { Link } from 'react-router-dom'
import { useQueries } from '@tanstack/react-query'
import { Badge, Button, Group, Paper, SimpleGrid, Skeleton, Text } from '@mantine/core'
import { IconArrowDownRight, IconArrowUpRight, IconBuildingBank, IconCash } from '@tabler/icons-react'
import { apiFetch, friendlyMessage, money } from '../../lib/api'
import { dhakaToday } from '../../lib/time'
import { queryKeys, useBranches } from '../../hooks/queries'
import PageHeader from '../../components/PageHeader'
import StatCard from '../../components/StatCard'
import EmptyState from '../../components/EmptyState'
import type { CollectionReport } from '../../lib/types'

/** Today's collection for every branch, using the existing collection endpoint. */
export default function AdminDashboardPage() {
  const branchesQ = useBranches()
  const branches = branchesQ.data ?? []
  const today = dhakaToday()
  // Only totals are needed here, so ask for one row of each list.
  const paging = { paymentsPage: 1, paymentsPageSize: 1, reversalsPage: 1, reversalsPageSize: 1 }

  const results = useQueries({
    queries: branches.map(b => ({
      queryKey: queryKeys.collection(b.id, today, paging),
      queryFn: () => apiFetch<CollectionReport>(
        `/branches/${b.id}/collections?date=${today}&paymentsPage=1&paymentsPageSize=1&reversalsPage=1&reversalsPageSize=1`),
    })),
  })

  const rows = branches.map((branch, i) => ({ branch, report: results[i].data, error: results[i].error }))
  const collected = rows.reduce((a, r) => a + (r.report?.totalCollected ?? 0), 0)
  const reversed = rows.reduce((a, r) => a + (r.report?.totalReversed ?? 0), 0)

  return <>
    <PageHeader title="Dashboard" subtitle={`Today at a glance · ${today} (Dhaka)`}>
      <Button component={Link} to="/admin" variant="subtle">← Admin setup</Button>
    </PageHeader>

    <SimpleGrid cols={{ base: 1, sm: 3 }} mb="lg">
      <StatCard label="Collected today" value={money(collected)} color="teal" icon={<IconArrowUpRight size={20} />} />
      <StatCard label="Reversed today" value={money(reversed)} color="red" icon={<IconArrowDownRight size={20} />} />
      <StatCard label="Net today" value={money(collected - reversed)} color="indigo" icon={<IconCash size={20} />} />
    </SimpleGrid>

    {branchesQ.isError && <Text c="red" mb="md">{friendlyMessage(branchesQ.error)}</Text>}

    {!branchesQ.isPending && branches.length === 0
      ? <Paper p="lg"><EmptyState icon={<IconBuildingBank size={22} />} title="No branches yet"
          description="Create a branch in Admin to see its daily collection here." /></Paper>
      : <SimpleGrid cols={{ base: 1, sm: 2, md: 3 }}>
          {rows.map(({ branch, report, error }) => (
            <Paper key={branch.id} p="lg">
              <Group justify="space-between" align="flex-start" mb="xs" wrap="nowrap">
                <div>
                  <Text fw={600}>{branch.name}</Text>
                  <Text size="xs" c="dimmed">Branch {branch.code}</Text>
                </div>
                {report && <Badge color={report.net >= 0 ? 'green' : 'red'}>{money(report.net)}</Badge>}
              </Group>
              {report ? <>
                <Group justify="space-between"><Text size="sm" c="dimmed">Collected</Text><Text size="sm" className="num">{money(report.totalCollected)}</Text></Group>
                <Group justify="space-between"><Text size="sm" c="dimmed">Reversed</Text><Text size="sm" className="num">{money(report.totalReversed)}</Text></Group>
                <Text size="xs" c="dimmed" mt="xs">
                  {report.paymentTotal} payment{report.paymentTotal === 1 ? '' : 's'},{' '}
                  {report.reversalTotal} reversal{report.reversalTotal === 1 ? '' : 's'}
                </Text>
              </> : error
                ? <Text size="sm" c="red">{friendlyMessage(error)}</Text>
                : <Skeleton h={60} mt="sm" />}
            </Paper>
          ))}
        </SimpleGrid>}
  </>
}
