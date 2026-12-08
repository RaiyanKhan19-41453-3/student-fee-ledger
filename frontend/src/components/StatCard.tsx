import { Group, Paper, Text, ThemeIcon } from '@mantine/core'
import type { ReactNode } from 'react'

export default function StatCard({ label, value, hint, color = 'indigo', icon }: {
  label: string
  value: ReactNode
  hint?: ReactNode
  color?: string
  icon?: ReactNode
}) {
  return (
    <Paper p="md">
      <Group justify="space-between" align="flex-start" wrap="nowrap">
        <div>
          <Text size="xs" tt="uppercase" fw={600} c="dimmed">{label}</Text>
          <Text fw={700} size="xl" mt={4} className="num">{value}</Text>
          {hint && <Text size="xs" c="dimmed" mt={2}>{hint}</Text>}
        </div>
        {icon && <ThemeIcon variant="light" color={color} size={38} radius="md">{icon}</ThemeIcon>}
      </Group>
    </Paper>
  )
}
