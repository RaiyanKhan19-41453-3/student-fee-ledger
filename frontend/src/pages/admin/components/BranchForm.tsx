import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Button, Group, Paper, TextInput, Title } from '@mantine/core'
import { IconBuildingBank } from '@tabler/icons-react'
import { apiFetch, friendlyMessage } from '../../../lib/api'
import { useLedger } from '../../../context/LedgerContext'
import { queryKeys } from '../../../hooks/queries'
import { useGuardedMutation } from '../../../hooks/useGuardedMutation'
import type { Branch } from '../../../lib/types'

interface BranchFormState {
  code?: string
  name?: string
}

export default function BranchForm() {
  const { setErr, setNotice } = useLedger()
  const qc = useQueryClient()
  const [form, setForm] = useState<BranchFormState>({})

  const create = useGuardedMutation<Branch, { code: string; name: string }>({
    mutationFn: body => apiFetch<Branch>('/branches', { method: 'POST', body }),
    onSuccess: () => {
      setForm({})
      setNotice('Branch created.')
      void qc.invalidateQueries({ queryKey: queryKeys.branches })
    },
    onError: e => setErr(friendlyMessage(e)),
  })

  return (
    <Paper p="md" withBorder radius="md">
      <Group gap="xs" mb="sm"><IconBuildingBank size={17} /><Title order={5}>New branch</Title></Group>
      <TextInput label="Code (2 digits)" placeholder="01" maxLength={2} value={form.code ?? ''}
        onChange={e => setForm({ ...form, code: e.target.value })} />
      <TextInput label="Name" placeholder="Dhaka - Dhanmondi" mt="sm" value={form.name ?? ''}
        onChange={e => setForm({ ...form, name: e.target.value })} />
      <Button mt="sm" loading={create.isPending} disabled={!form.code || !form.name}
        onClick={() => create.mutateGuarded({ code: form.code ?? '', name: form.name ?? '' })}>Create</Button>
    </Paper>
  )
}
