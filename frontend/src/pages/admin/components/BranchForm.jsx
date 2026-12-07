import { useState } from 'react'
import { Button, Paper, TextInput, Title } from '@mantine/core'
import { apiFetch } from '../../../lib/api.js'
import { useLedger } from '../../../context/LedgerContext.jsx'

export default function BranchForm() {
  const { refreshSetup, run, busy } = useLedger()
  const [form, setForm] = useState({})

  async function createBranch() {
    await run(async () => {
      await apiFetch('/branches', { method: 'POST', body: { code: form.code, name: form.name } })
      setForm({})
      await refreshSetup()
    }, 'Branch created.')
  }

  return (
    <Paper p="md" withBorder radius="md">
      <Title order={5} mb="sm">New branch</Title>
      <TextInput label="Code (2 digits)" placeholder="01" maxLength={2} value={form.code || ''}
        onChange={e => setForm({ ...form, code: e.target.value })} />
      <TextInput label="Name" placeholder="Dhaka - Dhanmondi" mt="sm" value={form.name || ''}
        onChange={e => setForm({ ...form, name: e.target.value })} />
      <Button mt="sm" loading={busy} onClick={createBranch}
        disabled={!form.code || !form.name}>Create</Button>
    </Paper>
  )
}
