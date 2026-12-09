import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  ActionIcon, Button, Group, NumberInput, Paper, Text, TextInput, Title,
} from '@mantine/core'
import { IconPlus, IconSchool, IconTrash } from '@tabler/icons-react'
import { apiFetch, friendlyMessage } from '../../../lib/api'
import { draftToCourses, type CourseDraft, type CourseInput } from '../../../lib/program'
import { useLedger } from '../../../context/LedgerContext'
import { queryKeys } from '../../../hooks/queries'
import { useGuardedMutation } from '../../../hooks/useGuardedMutation'
import type { Program } from '../../../lib/types'

export default function ProgramForm() {
  const { setErr, setNotice } = useLedger()
  const qc = useQueryClient()
  const [name, setName] = useState('')
  const [draft, setDraft] = useState<CourseDraft[]>([])

  const addRow = () => setDraft(d => [...d, { name: '', fee: '' }])
  const updateRow = (i: number, patch: Partial<CourseDraft>) =>
    setDraft(d => d.map((r, j) => j === i ? { ...r, ...patch } : r))
  const removeRow = (i: number) => setDraft(d => d.filter((_, j) => j !== i))

  const create = useGuardedMutation<Program, CourseInput[]>({
    mutationFn: courses => apiFetch<Program>('/programs', { method: 'POST', body: { name: name.trim(), courses } }),
    onSuccess: () => {
      setName(''); setDraft([])
      setNotice('Program created.')
      void qc.invalidateQueries({ queryKey: queryKeys.programsAll })
    },
    onError: e => setErr(friendlyMessage(e)),
  })

  const save = () => {
    const courses = draftToCourses(draft)
    if (courses) create.mutateGuarded(courses)
  }

  return (
    <Paper p="md" withBorder radius="md">
      <Group gap="xs" mb="sm"><IconSchool size={17} /><Title order={5}>New program</Title></Group>
      <TextInput label="Program name" placeholder="Web Development - Spring 2027" value={name}
        onChange={e => setName(e.target.value)} />

      <Text size="sm" fw={500} mt="sm">Courses</Text>
      {draft.length === 0 && <Text size="xs" c="dimmed">No courses yet - add at least one.</Text>}
      {draft.map((row, i) => (
        <Group key={i} align="flex-end" mt="xs" wrap="nowrap">
          <TextInput label={i === 0 ? 'Course name' : undefined} placeholder="Frontend"
            style={{ flex: 2 }} value={row.name}
            onChange={e => updateRow(i, { name: e.target.value })} />
          <NumberInput label={i === 0 ? 'Fee (Taka)' : undefined} placeholder="5000" min={0}
            decimalScale={0} allowDecimal={false} style={{ flex: 1 }} value={row.fee}
            onChange={v => updateRow(i, { fee: v })} />
          <ActionIcon color="red" variant="light" size="lg" aria-label="Remove course"
            onClick={() => removeRow(i)}><IconTrash size={16} /></ActionIcon>
        </Group>
      ))}

      <Group mt="sm">
        <Button variant="light" leftSection={<IconPlus size={16} />} onClick={addRow}>Add course</Button>
        <Button loading={create.isPending} onClick={save}
          disabled={!name.trim() || !draftToCourses(draft)}>Create program</Button>
      </Group>
    </Paper>
  )
}
