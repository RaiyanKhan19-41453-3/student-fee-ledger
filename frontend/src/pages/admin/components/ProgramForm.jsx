import { useState } from 'react'
import {
  ActionIcon, Button, Group, NumberInput, Paper, Text, TextInput, Title,
} from '@mantine/core'
import { IconPlus, IconTrash } from '@tabler/icons-react'
import { apiFetch } from '../../../lib/api.js'
import { draftToCourses } from '../../../lib/program.js'
import { useLedger } from '../../../context/LedgerContext.jsx'

export default function ProgramForm() {
  const { refreshSetup, run, busy } = useLedger()
  const [name, setName] = useState('')
  const [draft, setDraft] = useState([])

  const addRow = () => setDraft(d => [...d, { name: '', fee: '' }])
  const updateRow = (i, patch) => setDraft(d => d.map((r, j) => j === i ? { ...r, ...patch } : r))
  const removeRow = i => setDraft(d => d.filter((_, j) => j !== i))

  async function createProgram() {
    const courses = draftToCourses(draft)
    if (!courses) return
    await run(async () => {
      await apiFetch('/programs', { method: 'POST', body: { name: name.trim(), courses } })
      setName(''); setDraft([])
      await refreshSetup()
    }, 'Program created.')
  }

  return (
    <Paper p="md" withBorder radius="md">
      <Title order={5} mb="sm">New program</Title>
      <TextInput label="Program name" placeholder="Web Development - Spring 2027" value={name}
        onChange={e => setName(e.target.value)} />

      <Text size="sm" fw={500} mt="sm">Courses</Text>
      {draft.length === 0 && <Text size="xs" c="dimmed">No courses yet — add at least one.</Text>}
      {draft.map((row, i) => (
        <Group key={i} align="flex-end" mt="xs" wrap="nowrap">
          <TextInput label={i === 0 ? 'Course name' : undefined} placeholder="Frontend"
            style={{ flex: 2 }} value={row.name}
            onChange={e => updateRow(i, { name: e.target.value })} />
          <NumberInput label={i === 0 ? 'Fee (Taka)' : undefined} placeholder="5000" min={1} decimalScale={0} allowDecimal={false}
            style={{ flex: 1 }} value={row.fee}
            onChange={v => updateRow(i, { fee: v })} />
          <ActionIcon color="red" variant="light" size="lg" aria-label="Remove course"
            onClick={() => removeRow(i)}><IconTrash size={16} /></ActionIcon>
        </Group>
      ))}

      <Group mt="sm">
        <Button variant="light" leftSection={<IconPlus size={16} />} onClick={addRow}>Add course</Button>
        <Button loading={busy} onClick={createProgram}
          disabled={!name.trim() || !draftToCourses(draft)}>Create program</Button>
      </Group>
    </Paper>
  )
}
