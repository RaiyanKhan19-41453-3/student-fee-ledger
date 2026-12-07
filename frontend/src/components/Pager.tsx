import { Button, Group, Text } from '@mantine/core'
import type { PageResult } from '../lib/pagination'

type PagerProps = Omit<PageResult<unknown>, 'items'> & { setPage: (page: number) => void }

export default function Pager({ page, pageCount, total, from, to, setPage }: PagerProps) {
  if (total === 0 || pageCount <= 1) return null
  return (
    <Group justify="space-between" px="xs" py={6}>
      <Text size="xs" c="dimmed">{from}-{to} of {total}</Text>
      <Group gap="xs">
        <Button size="xs" variant="light" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button>
        <Text size="xs" c="dimmed">Page {page} / {pageCount}</Text>
        <Button size="xs" variant="light" disabled={page >= pageCount} onClick={() => setPage(page + 1)}>Next</Button>
      </Group>
    </Group>
  )
}
