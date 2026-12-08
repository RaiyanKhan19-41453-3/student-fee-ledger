import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Button, NumberInput, Paper, Select, Title } from '@mantine/core'
import { apiFetch, friendlyMessage, money } from '../../../lib/api'
import { useLedger } from '../../../context/LedgerContext'
import { queryKeys } from '../../../hooks/queries'
import { useGuardedMutation } from '../../../hooks/useGuardedMutation'
import type { Program } from '../../../lib/types'

export default function CourseFeeForm({ programs }: { programs: Program[] }) {
  const { setErr, setNotice } = useLedger()
  const qc = useQueryClient()
  const [courseId, setCourseId] = useState<string | null>(null)
  const [amount, setAmount] = useState<number | string>(0)

  const patch = useGuardedMutation<Program, { courseId: string; feeAmount: number }>({
    mutationFn: ({ courseId, feeAmount }) =>
      apiFetch<Program>(`/courses/${courseId}`, { method: 'PATCH', body: { feeAmount } }),
    onSuccess: () => {
      setCourseId(null); setAmount(0)
      setNotice('Fee updated - existing students unchanged.')
      void qc.invalidateQueries({ queryKey: queryKeys.programsAll })
    },
    onError: e => setErr(friendlyMessage(e)),
  })

  return (
    <Paper p="md" withBorder radius="md">
      <Title order={5} mb="sm">Change course fee</Title>
      <Select label="Course"
        data={programs.flatMap(p => p.courses.map(c => ({ value: c.id, label: `${c.name} - ${money(c.feeAmount)}` })))}
        value={courseId} onChange={setCourseId} />
      <NumberInput label="New fee" min={1} mt="sm" decimalScale={0} allowDecimal={false}
        value={amount} onChange={setAmount} />
      <Button mt="sm" loading={patch.isPending} disabled={!courseId || !amount}
        onClick={() => {
          if (courseId) patch.mutateGuarded({ courseId, feeAmount: Number(amount) })
        }}>Update</Button>
    </Paper>
  )
}
