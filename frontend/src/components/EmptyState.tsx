import { Center, Stack, Text, ThemeIcon } from '@mantine/core'
import type { ReactNode } from 'react'

export default function EmptyState({ icon, title, description }: {
  icon: ReactNode
  title: string
  description?: string
}) {
  return (
    <Center py="xl">
      <Stack align="center" gap={6}>
        <ThemeIcon variant="light" color="gray" size={44} radius="xl">{icon}</ThemeIcon>
        <Text fw={600}>{title}</Text>
        {description && <Text size="sm" c="dimmed" ta="center">{description}</Text>}
      </Stack>
    </Center>
  )
}
