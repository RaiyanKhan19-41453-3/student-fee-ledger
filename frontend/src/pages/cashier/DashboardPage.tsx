import { useQueries } from '@tanstack/react-query'
import { Alert, Badge, Group, Paper, SimpleGrid, Text, Title } from '@mantine/core'
import { apiFetch, friendlyMessage, money } from '../../lib/api'
import { dhakaToday } from '../../lib/time'
import { queryKeys, useBranches } from '../../hooks/queries'
import type { CollectionReport } from '../../lib/types'

/** Today's collection for every branch, using the existing collection endpoint. */
export default function DashboardPage() {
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
    <Group justify="space-between" mb="md">
      <Title order={3}>Today at a glance</Title>
      <Text c="dimmed">{today} (Dhaka)</Text>
    </Group>

    {branchesQ.isError && <Alert color="red" mb="md">{friendlyMessage(branchesQ.error)}</Alert>}
    {!branchesQ.isPending && branches.length === 0 &&
      <Text c="dimmed">No branches yet. Create one in Admin.</Text>}

    <SimpleGrid cols={{ base: 1, sm: 2, md: 3 }}>
      {rows.map(({ branch, report, error }) => (
        <Paper key={branch.id} p="md" withBorder radius="md">
          <Text fw={600}>{branch.code} - {branch.name}</Text>
          {report ? <>
            <Text size="sm" mt="xs">Collected {money(report.totalCollected)}</Text>
            <Text size="sm">Reversed {money(report.totalReversed)}</Text>
            <Badge mt="xs" color={report.net >= 0 ? 'green' : 'red'}>Net {money(report.net)}</Badge>
            <Text size="xs" c="dimmed" mt="xs">
              {report.payments.length} payment{report.payments.length === 1 ? '' : 's'},{' '}
              {report.reversals.length} reversal{report.reversals.length === 1 ? '' : 's'}
            </Text>
          </> : error
            ? <Text size="sm" c="red" mt="xs">{friendlyMessage(error)}</Text>
            : <Text size="sm" c="dimmed" mt="xs">Loading…</Text>}
        </Paper>
      ))}
    </SimpleGrid>

    {branches.length > 0 && <Paper mt="md" p="md" withBorder radius="md">
      <Text fw={600}>All branches today</Text>
      <Text>Collected {money(collected)} · Reversed {money(reversed)} · Net {money(collected - reversed)}</Text>
    </Paper>}
  </>
}
