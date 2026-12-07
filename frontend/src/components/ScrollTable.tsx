import { Table } from '@mantine/core'
import type { ComponentProps } from 'react'

type Props = ComponentProps<typeof Table>

/** A Table that scrolls horizontally inside its card on narrow screens. */
export default function ScrollTable({ children, ...props }: Props) {
  return (
    <Table.ScrollContainer minWidth={560}>
      <Table {...props}>{children}</Table>
    </Table.ScrollContainer>
  )
}
