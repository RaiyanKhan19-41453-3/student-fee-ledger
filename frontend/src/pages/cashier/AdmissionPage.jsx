import { useState } from 'react'
import {
  Button, Divider, Group, NumberInput, Paper, Select, Table, Text, TextInput, Title,
} from '@mantine/core'
import ScrollTable from '../../components/ScrollTable.jsx'
import { apiFetch, money } from '../../lib/api.js'
import { allocateDiscount } from '../../lib/money.js'
import { useLedger } from '../../context/LedgerContext.jsx'

export default function AdmissionPage() {
  const { branch, programs, run, busy } = useLedger()
  const [form, setForm] = useState({ discount: 0, courseIds: [] })
  const [preview, setPreview] = useState(null)
  const chosenProgram = programs.find(p => p.id === form.programId)

  async function enroll() {
    await run(async () => {
      const r = await apiFetch('/students', {
        method: 'POST',
        body: {
          studentName: form.sname, mobile: form.mobile, branchId: branch?.id,
          programId: form.programId, courseIds: form.courseIds || [],
          discountPercent: Number(form.discount || 0)
        }
      })
      setForm({ discount: 0, courseIds: [] })
      setPreview(r)
    }, 'Admission saved.')
  }

  return <>
    <Paper p="md" withBorder radius="md" mb="md">
      <Title order={4} mb="sm">New admission</Title>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(220px,1fr))', gap: 12 }}>
        <TextInput label="Student name" value={form.sname || ''}
          onChange={e => setForm({ ...form, sname: e.target.value })} />
        <TextInput label="Mobile" value={form.mobile || ''}
          onChange={e => setForm({ ...form, mobile: e.target.value })} />
        <Select label="Program" data={programs.map(p => ({ value: p.id, label: p.name }))}
          value={form.programId || null}
          onChange={v => setForm({ ...form, programId: v, courseIds: [] })} />
        <NumberInput label="Discount %" min={0} max={100} decimalScale={2} value={form.discount ?? 0}
          onChange={v => setForm({ ...form, discount: v })} />
      </div>

      {chosenProgram && <>
        <Divider label="Choose courses" labelPosition="left" my="md" />
        <Group>
          {chosenProgram.courses.map(c => (
            <Button key={c.id} size="sm"
              variant={(form.courseIds || []).includes(c.id) ? 'filled' : 'light'}
              onClick={() => {
                const ids = form.courseIds || []
                setForm({ ...form, courseIds: ids.includes(c.id) ? ids.filter(x => x !== c.id) : [...ids, c.id] })
              }}>
              {c.name} · {money(c.feeAmount)}
            </Button>
          ))}
        </Group>
      </>}

      <Button mt="md" loading={busy}
        disabled={!branch || !form.programId || !(form.courseIds || []).length}
        onClick={enroll}>Save admission</Button>
    </Paper>

    {preview && (() => {
      // Display-only split of the one rounded total discount; stored totals are authoritative.
      const shares = allocateDiscount(preview.courses.map(c => c.feeAmount), preview.discountAmount)
      return <Paper p="md" withBorder radius="md">
        <Title order={5}>Preview — {preview.studentName}</Title>
        <ScrollTable mt="sm">
          <Table.Thead><Table.Tr><Table.Th>Course</Table.Th><Table.Th>Fee (snapshot)</Table.Th><Table.Th>Discount</Table.Th><Table.Th>Payable</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>
            {preview.courses.map((c, i) => (
              <Table.Tr key={c.courseId}>
                <Table.Td>{c.courseName}</Table.Td><Table.Td>{money(c.feeAmount)}</Table.Td>
                <Table.Td>-{money(shares[i])}</Table.Td><Table.Td>{money(c.feeAmount - shares[i])}</Table.Td>
              </Table.Tr>
            ))}
            <Table.Tr>
              <Table.Td fw={700}>Total</Table.Td><Table.Td fw={700}>{money(preview.totalFee)}</Table.Td>
              <Table.Td fw={700}>-{money(preview.discountAmount)}</Table.Td><Table.Td fw={700}>{money(preview.totalPayable)}</Table.Td>
            </Table.Tr>
          </Table.Tbody>
        </ScrollTable>
        <Text mt="sm">Discount {preview.discountPercent}% · rounded once on the total (half-up), then split for display only.</Text>
        <Title order={4} mt="sm">Payable {money(preview.totalPayable)}</Title>
      </Paper>
    })()}
  </>
}
