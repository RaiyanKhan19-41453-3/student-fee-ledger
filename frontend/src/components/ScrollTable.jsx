import { Table } from '@mantine/core'

/** A Table that scrolls horizontally inside its card on narrow screens. */
export default function ScrollTable({ children, ...props }) {
  return (
    <Table.ScrollContainer minWidth={560}>
      <Table {...props}>{children}</Table>
    </Table.ScrollContainer>
  )
}
