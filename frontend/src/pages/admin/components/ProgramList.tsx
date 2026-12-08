import { useState } from 'react'
import { Badge, Divider, Group, Paper, Text } from '@mantine/core'
import { friendlyMessage, money } from '../../../lib/api'
import { useProgramsPage } from '../../../hooks/queries'
import Pager from '../../../components/Pager'

const PAGE_SIZE = 10

export default function ProgramList() {
  const [page, setPage] = useState(1)
  const programsQ = useProgramsPage(page, PAGE_SIZE)
  const programs = programsQ.data?.items ?? []
  const total = programsQ.data?.total ?? 0
  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE))

  return <>
    <Divider label="Programs" labelPosition="left" my="lg" />
    {programsQ.isError && <Text c="red" size="sm">{friendlyMessage(programsQ.error)}</Text>}
    {!programsQ.isPending && programs.length === 0 && <Text c="dimmed" size="sm">No programs yet.</Text>}
    {programs.map(p => (
      <Paper key={p.id} p="sm" withBorder mb="xs" radius="md">
        <Text fw={600}>{p.name}</Text>
        <Group gap="xs">
          {p.courses.map(c => <Badge key={c.id} variant="light">{c.name}: {money(c.feeAmount)}</Badge>)}
        </Group>
      </Paper>
    ))}
    <Pager page={page} pageCount={pageCount} total={total}
      from={total ? (page - 1) * PAGE_SIZE + 1 : 0} to={Math.min(page * PAGE_SIZE, total)}
      setPage={setPage} />
  </>
}
