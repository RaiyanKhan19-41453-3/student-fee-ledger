import { useState } from 'react'
import { Button, NumberInput, Paper, Select, Title } from '@mantine/core'
import { apiFetch, money } from '../../../lib/api.js'
import { useLedger } from '../../../context/LedgerContext.jsx'

export default function CourseFeeForm({ programs }) {
  const { refreshSetup, run, busy } = useLedger()
  const [courseId, setCourseId] = useState(null)
  const [amount, setAmount] = useState(0)

  async function updateFee() {
    await run(async () => {
      await apiFetch(`/courses/${courseId}`, { method: 'PATCH', body: { feeAmount: Number(amount) } })
      setCourseId(null); setAmount(0)
      await refreshSetup()
    }, 'Fee updated — existing students unchanged.')
  }

  return (
    <Paper p="md" withBorder radius="md">
      <Title order={5} mb="sm">Change course fee</Title>
      <Select label="Course"
        data={programs.flatMap(p => p.courses.map(c => ({ value: c.id, label: `${c.name} — ${money(c.feeAmount)}` })))}
        value={courseId} onChange={setCourseId} />
      <NumberInput label="New fee" min={1} mt="sm" decimalScale={0} allowDecimal={false} value={amount} onChange={setAmount} />
      <Button mt="sm" loading={busy} disabled={!courseId || !amount} onClick={updateFee}>Update</Button>
    </Paper>
  )
}
