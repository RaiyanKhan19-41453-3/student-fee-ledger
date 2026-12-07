import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Badge, Button, Group, Paper, Table, TextInput } from '@mantine/core'
import ScrollTable from '../../components/ScrollTable.jsx'
import { apiFetch, friendlyMessage, money } from '../../lib/api.js'
import { useLedger } from '../../context/LedgerContext.jsx'

export default function StudentsPage() {
  const { setErr } = useLedger()
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [students, setStudents] = useState([])

  const load = useCallback(async () => {
    try {
      setStudents(await apiFetch('/students' + (search ? `?search=${encodeURIComponent(search)}` : '')))
    } catch (e) { setErr(friendlyMessage(e)) }
  }, [search, setErr])

  useEffect(() => { load() }, [load])

  return <>
    <Group mb="md">
      <TextInput placeholder="Search name or mobile" value={search}
        onChange={e => setSearch(e.target.value)} w={320} />
      <Button variant="light" onClick={load}>Search</Button>
    </Group>
    <Paper withBorder radius="md">
      <ScrollTable striped highlightOnHover>
        <Table.Thead><Table.Tr>
          <Table.Th>Name</Table.Th><Table.Th>Mobile</Table.Th><Table.Th>Program</Table.Th>
          <Table.Th>Payable</Table.Th><Table.Th>Paid</Table.Th><Table.Th>Due</Table.Th><Table.Th />
        </Table.Tr></Table.Thead>
        <Table.Tbody>{students.map(s => (
          <Table.Tr key={s.id}>
            <Table.Td>{s.studentName}</Table.Td><Table.Td>{s.mobile}</Table.Td><Table.Td>{s.programName}</Table.Td>
            <Table.Td>{money(s.totalPayable)}</Table.Td><Table.Td>{money(s.totalPaid)}</Table.Td>
            <Table.Td><Badge color={s.due > 0 ? 'orange' : 'green'}>{money(s.due)}</Badge></Table.Td>
            <Table.Td><Button size="xs" variant="light" onClick={() => navigate(`/students/${s.id}`)}>Details</Button></Table.Td>
          </Table.Tr>
        ))}</Table.Tbody>
      </ScrollTable>
    </Paper>
  </>
}
