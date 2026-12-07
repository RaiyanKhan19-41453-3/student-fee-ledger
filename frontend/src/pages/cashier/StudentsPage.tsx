import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Alert, Badge, Button, Group, Paper, Table, Text, TextInput } from '@mantine/core'
import { friendlyMessage, money } from '../../lib/api'
import { useStudents } from '../../hooks/queries'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'

const PAGE_SIZE = 20

export default function StudentsPage() {
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  // Server-side paging: the API slices and reports the total.
  const studentsQ = useStudents(search, page, PAGE_SIZE)
  const students = studentsQ.data?.items ?? []
  const total = studentsQ.data?.total ?? 0
  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE))
  const pager = {
    page,
    pageCount,
    total,
    from: total ? (page - 1) * PAGE_SIZE + 1 : 0,
    to: Math.min(page * PAGE_SIZE, total),
    setPage,
  }

  return <>
    <Group mb="md">
      <TextInput placeholder="Search name or mobile" value={search}
        onChange={e => { setSearch(e.target.value); setPage(1) }} w={320} />
      <Button variant="light" onClick={() => studentsQ.refetch()}>Search</Button>
    </Group>

    {studentsQ.isError && <Alert color="red" mb="md">{friendlyMessage(studentsQ.error)}</Alert>}
    {studentsQ.isPending && <Text c="dimmed" mb="sm">Loading students…</Text>}

    <Paper withBorder radius="md">
      <ScrollTable striped highlightOnHover>
        <Table.Thead><Table.Tr>
          <Table.Th>Name</Table.Th><Table.Th>Mobile</Table.Th><Table.Th>Program</Table.Th>
          <Table.Th>Payable</Table.Th><Table.Th>Paid</Table.Th><Table.Th>Due</Table.Th><Table.Th />
        </Table.Tr></Table.Thead>
        <Table.Tbody>
          {students.map(s => (
            <Table.Tr key={s.id}>
              <Table.Td>{s.studentName}</Table.Td><Table.Td>{s.mobile}</Table.Td><Table.Td>{s.programName}</Table.Td>
              <Table.Td>{money(s.totalPayable)}</Table.Td><Table.Td>{money(s.totalPaid)}</Table.Td>
              <Table.Td><Badge color={s.due > 0 ? 'orange' : 'green'}>{money(s.due)}</Badge></Table.Td>
              <Table.Td><Button size="xs" variant="light" onClick={() => navigate(`/students/${s.id}`)}>Details</Button></Table.Td>
            </Table.Tr>
          ))}
          {!studentsQ.isPending && students.length === 0 &&
            <Table.Tr><Table.Td colSpan={7}><Text c="dimmed" size="sm">No students match.</Text></Table.Td></Table.Tr>}
        </Table.Tbody>
      </ScrollTable>
      <Pager {...pager} />
    </Paper>
  </>
}
