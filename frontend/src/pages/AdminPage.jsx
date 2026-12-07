import { useState } from 'react'
import {
  ActionIcon, Badge, Button, Divider, Group, NumberInput, Paper, Select, SimpleGrid, Text, TextInput, Title,
} from '@mantine/core'
import { IconPlus, IconTrash } from '@tabler/icons-react'
import { apiFetch, money } from '../api.js'
import { draftToCourses } from '../program.js'
import { useLedger } from '../context.jsx'

export default function AdminPage() {
  const { programs, refreshSetup, run, busy } = useLedger()
  const [branchForm, setBranchForm] = useState({})
  const [programForm, setProgramForm] = useState({ courseDraft: [] })
  const [feeForm, setFeeForm] = useState({})

  const setDraft = fn => setProgramForm(f => ({ ...f, courseDraft: fn(f.courseDraft || []) }))
  const addCourseRow = () => setDraft(d => [...d, { name: '', fee: '' }])
  const updateCourseRow = (i, patch) => setDraft(d => d.map((r, j) => j === i ? { ...r, ...patch } : r))
  const removeCourseRow = i => setDraft(d => d.filter((_, j) => j !== i))

  async function createBranch() {
    await run(async () => {
      await apiFetch('/branches', { method: 'POST', body: { code: branchForm.code, name: branchForm.name } })
      setBranchForm({})
      await refreshSetup()
    }, 'Branch created.')
  }

  async function createProgram() {
    const courses = draftToCourses(programForm.courseDraft)
    if (!courses) return
    await run(async () => {
      await apiFetch('/programs', { method: 'POST', body: { name: programForm.name.trim(), courses } })
      setProgramForm({ courseDraft: [] })
      await refreshSetup()
    }, 'Program created.')
  }

  async function patchFee() {
    await run(async () => {
      await apiFetch(`/courses/${feeForm.courseId}`, { method: 'PATCH', body: { feeAmount: Number(feeForm.amount) } })
      setFeeForm({})
      await refreshSetup()
    }, 'Fee updated — existing students unchanged.')
  }

  return <>
    <Title order={3} mb="md">Admin setup</Title>
    <SimpleGrid cols={{ base: 1, md: 3 }}>
      <Paper p="md" withBorder radius="md">
        <Title order={5} mb="sm">New branch</Title>
        <TextInput label="Code (2 digits)" placeholder="01" maxLength={2} value={branchForm.code || ''}
          onChange={e => setBranchForm({ ...branchForm, code: e.target.value })} />
        <TextInput label="Name" placeholder="Dhaka - Dhanmondi" mt="sm" value={branchForm.name || ''}
          onChange={e => setBranchForm({ ...branchForm, name: e.target.value })} />
        <Button mt="sm" loading={busy} onClick={createBranch}
          disabled={!branchForm.code || !branchForm.name}>Create</Button>
      </Paper>

      <Paper p="md" withBorder radius="md">
        <Title order={5} mb="sm">New program</Title>
        <TextInput label="Program name" placeholder="Web Development - Spring 2027" value={programForm.name || ''}
          onChange={e => setProgramForm({ ...programForm, name: e.target.value })} />

        <Text size="sm" fw={500} mt="sm">Courses</Text>
        {(programForm.courseDraft || []).length === 0 &&
          <Text size="xs" c="dimmed">No courses yet — add at least one.</Text>}
        {(programForm.courseDraft || []).map((row, i) => (
          <Group key={i} align="flex-end" mt="xs" wrap="nowrap">
            <TextInput label={i === 0 ? 'Course name' : undefined} placeholder="Frontend"
              style={{ flex: 2 }} value={row.name}
              onChange={e => updateCourseRow(i, { name: e.target.value })} />
            <NumberInput label={i === 0 ? 'Fee (Taka)' : undefined} placeholder="5000" min={1}
              style={{ flex: 1 }} value={row.fee}
              onChange={v => updateCourseRow(i, { fee: v })} />
            <ActionIcon color="red" variant="light" size="lg" aria-label="Remove course"
              onClick={() => removeCourseRow(i)}><IconTrash size={16} /></ActionIcon>
          </Group>
        ))}
        <Group mt="sm">
          <Button variant="light" leftSection={<IconPlus size={16} />} onClick={addCourseRow}>Add course</Button>
          <Button loading={busy} onClick={createProgram}
            disabled={!programForm.name?.trim() || !draftToCourses(programForm.courseDraft)}>Create program</Button>
        </Group>
      </Paper>

      <Paper p="md" withBorder radius="md">
        <Title order={5} mb="sm">Change course fee</Title>
        <Select label="Course"
          data={programs.flatMap(p => p.courses.map(c => ({ value: c.id, label: `${c.name} — ${money(c.feeAmount)}` })))}
          value={feeForm.courseId || null} onChange={v => setFeeForm({ ...feeForm, courseId: v })} />
        <NumberInput label="New fee" min={1} mt="sm" value={feeForm.amount ?? 0}
          onChange={v => setFeeForm({ ...feeForm, amount: v })} />
        <Button mt="sm" loading={busy} disabled={!feeForm.courseId || !feeForm.amount} onClick={patchFee}>Update</Button>
      </Paper>
    </SimpleGrid>

    <Divider label="Programs" labelPosition="left" my="lg" />
    {programs.map(p => <Paper key={p.id} p="sm" withBorder mb="xs" radius="md">
      <Text fw={600}>{p.name}</Text>
      <Group gap="xs">{p.courses.map(c => <Badge key={c.id} variant="light">{c.name}: {money(c.feeAmount)}</Badge>)}</Group>
    </Paper>)}
  </>
}
