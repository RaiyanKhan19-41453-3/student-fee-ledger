import { Badge, Divider, Group, Paper, Text } from '@mantine/core'
import { money } from '../../../lib/api'
import type { Program } from '../../../lib/types'

export default function ProgramList({ programs }: { programs: Program[] }) {
  return <>
    <Divider label="Programs" labelPosition="left" my="lg" />
    {programs.length === 0 && <Text c="dimmed" size="sm">No programs yet.</Text>}
    {programs.map(p => (
      <Paper key={p.id} p="sm" withBorder mb="xs" radius="md">
        <Text fw={600}>{p.name}</Text>
        <Group gap="xs">
          {p.courses.map(c => <Badge key={c.id} variant="light">{c.name}: {money(c.feeAmount)}</Badge>)}
        </Group>
      </Paper>
    ))}
  </>
}
