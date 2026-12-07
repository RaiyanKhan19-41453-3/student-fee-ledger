import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Alert, Badge, Button, Group, Paper, Table, Text, TextInput } from '@mantine/core'
import { friendlyMessage, money } from '../../lib/api'
import { useStudents } from '../../hooks/queries'
import { usePaged } from '../../hooks/usePaged'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'

export default function StudentsPage() {
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const studentsQ = useStudents(search)
  const students = studentsQ.data ?? []
  const paged = usePaged(students, 20)

  // A person with several programs appears once per enrollment: flag repeats.
  const mobileCounts = students.reduce<Record<string, number>>((acc, s) => {
    acc[s.mobile] = (acc[s.mobile] ?? 0) + 1
    return acc
  }, {})

  return <>
    <Group mb="md">
      <TextInput placeholder="Search name or mobile" value={search}
        onChange={e => { setSearch(e.target.value); paged.setPage(1) }} w={320} />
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
          {paged.items.map(s => (
            <Table.Tr key={s.id}>
              <Table.Td>{s.studentName}</Table.Td>
              <Table.Td>
                {s.mobile}
                {mobileCounts[s.mobile] > 1 &&
                  <Badge ml={6} size="xs" color="blue" variant="light">{mobileCounts[s.mobile]} enrollments</Badge>}
              </Table.Td>
              <Table.Td>{s.programName}</Table.Td>
              <Table.Td>{money(s.totalPayable)}</Table.Td><Table.Td>{money(s.totalPaid)}</Table.Td>
              <Table.Td><Badge color={s.due > 0 ? 'orange' : 'green'}>{money(s.due)}</Badge></Table.Td>
              <Table.Td><Button size="xs" variant="light" onClick={() => navigate(`/students/${s.id}`)}>Details</Button></Table.Td>
            </Table.Tr>
          ))}
          {!studentsQ.isPending && students.length === 0 &&
            <Table.Tr><Table.Td colSpan={7}><Text c="dimmed" size="sm">No students match.</Text></Table.Td></Table.Tr>}
        </Table.Tbody>
      </ScrollTable>
      <Pager {...paged} />
    </Paper>
  </>
}
