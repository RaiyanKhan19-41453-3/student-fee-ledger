import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Alert, Badge, Button, Group, Paper, Skeleton, Stack, Table, TextInput } from '@mantine/core'
import { IconSearch, IconUsers } from '@tabler/icons-react'
import { friendlyMessage, money } from '../../lib/api'
import { useStudents } from '../../hooks/queries'
import ScrollTable from '../../components/ScrollTable'
import Pager from '../../components/Pager'
import PageHeader from '../../components/PageHeader'
import EmptyState from '../../components/EmptyState'

const PAGE_SIZE = 20

export default function StudentsPage() {
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  // Debounce typing: one request per pause, not one per keystroke.
  const [query, setQuery] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setQuery(search), 250)
    return () => clearTimeout(t)
  }, [search])
  // Server-side paging: the API slices and reports the total.
  const studentsQ = useStudents(query, page, PAGE_SIZE)
  const students = studentsQ.data?.items ?? []
  const total = studentsQ.data?.total ?? 0
  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE))

  return <>
    <PageHeader title="Students" subtitle="Search by name or mobile, then open a student's account." />

    <Paper p="md" mb="md">
      <Group>
        <TextInput leftSection={<IconSearch size={16} />} placeholder="Search name or mobile" value={search}
          onChange={e => { setSearch(e.target.value); setPage(1) }} w={340} />
        <Button variant="light" onClick={() => studentsQ.refetch()}>Search</Button>
      </Group>
    </Paper>

    {studentsQ.isError && <Alert color="red" mb="md">{friendlyMessage(studentsQ.error)}</Alert>}

    <Paper>
      {studentsQ.isPending ? (
        <Stack gap="sm" p="md">{[0, 1, 2, 3, 4].map(i => <Skeleton key={i} h={26} />)}</Stack>
      ) : students.length === 0 ? (
        <EmptyState icon={<IconUsers size={22} />} title="No students found"
          description={search ? 'Try a different name or mobile number.' : 'Admissions will appear here.'} />
      ) : (
        <ScrollTable striped highlightOnHover>
          <Table.Thead><Table.Tr>
            <Table.Th>Name</Table.Th><Table.Th>Mobile</Table.Th><Table.Th>Program</Table.Th>
            <Table.Th ta="right">Payable</Table.Th><Table.Th ta="right">Paid</Table.Th>
            <Table.Th ta="right">Due</Table.Th><Table.Th />
          </Table.Tr></Table.Thead>
          <Table.Tbody>
            {students.map(s => (
              <Table.Tr key={s.id}>
                <Table.Td fw={500}>{s.studentName}</Table.Td><Table.Td>{s.mobile}</Table.Td><Table.Td>{s.programName}</Table.Td>
                <Table.Td ta="right" className="num">{money(s.totalPayable)}</Table.Td>
                <Table.Td ta="right" className="num">{money(s.totalPaid)}</Table.Td>
                <Table.Td ta="right"><Badge color={s.due > 0 ? 'orange' : 'green'}>{money(s.due)}</Badge></Table.Td>
                <Table.Td><Button size="xs" variant="light" onClick={() => navigate(`/students/${s.id}`)}>Details</Button></Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </ScrollTable>
      )}
      <Pager page={page} pageCount={pageCount} total={total}
        from={total ? (page - 1) * PAGE_SIZE + 1 : 0} to={Math.min(page * PAGE_SIZE, total)}
        setPage={setPage} />
    </Paper>
  </>
}
