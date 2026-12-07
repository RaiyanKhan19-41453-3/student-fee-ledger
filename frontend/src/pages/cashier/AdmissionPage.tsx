import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  Alert, Button, Divider, Group, NumberInput, Paper, Select, Table, Text, TextInput, Title,
} from '@mantine/core'
import { apiFetch, friendlyMessage, money } from '../../lib/api'
import { allocateDiscount, discountAmount } from '../../lib/money'
import { useLedger } from '../../context/LedgerContext'
import { queryKeys, usePrograms, useStudents } from '../../hooks/queries'
import { useGuardedMutation } from '../../hooks/useGuardedMutation'
import ScrollTable from '../../components/ScrollTable'
import type { Enrollment } from '../../lib/types'

interface AdmissionForm {
  sname?: string
  mobile?: string
  programId?: string | null
  courseIds: string[]
  discount: number | string
}

interface EnrollmentInput {
  studentName?: string
  mobile?: string
  branchId?: string
  programId?: string
  courseIds: string[]
  discountPercent: number
}

export default function AdmissionPage() {
  const { branch, setErr, setNotice } = useLedger()
  const programsQ = usePrograms()
  const programs = programsQ.data ?? []
  const qc = useQueryClient()
  const [form, setForm] = useState<AdmissionForm>({ discount: 0, courseIds: [] })
  const [preview, setPreview] = useState<Enrollment | null>(null)
  const chosenProgram = programs.find(p => p.id === form.programId)
  // Live money summary before saving; the server recomputes and is authoritative.
  const selectedCourses = chosenProgram?.courses.filter(c => form.courseIds.includes(c.id)) ?? []
  const previewTotalFee = selectedCourses.reduce((a, c) => a + c.feeAmount, 0)
  const previewDiscount = discountAmount(previewTotalFee, Number(form.discount || 0))
  const previewPayable = previewTotalFee - previewDiscount
  // Warn (do not block) if this person already has an enrollment in this program.
  const mobile = form.mobile?.trim() ?? ''
  const sameMobileQ = useStudents(mobile, mobile.length >= 6)
  const duplicates = chosenProgram
    ? (sameMobileQ.data ?? []).filter(s => s.programName === chosenProgram.name)
    : []

  const enroll = useGuardedMutation<Enrollment, EnrollmentInput>({
    mutationFn: body => apiFetch<Enrollment>('/students', { method: 'POST', body }),
    onSuccess: r => {
      setPreview(r)
      setForm({ discount: 0, courseIds: [] })
      setNotice('Admission saved.')
      void qc.invalidateQueries({ queryKey: queryKeys.studentsAll })
    },
    onError: e => setErr(friendlyMessage(e)),
  })

  return <>
    <Paper p="md" withBorder radius="md" mb="md">
      <Title order={4} mb="sm">New admission</Title>
      {programsQ.isError && <Alert color="red" mb="sm">{friendlyMessage(programsQ.error)}</Alert>}
      {!programsQ.isPending && programs.length === 0 &&
        <Text size="sm" c="dimmed" mb="sm">No programs yet. Create one in Admin first.</Text>}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(220px,1fr))', gap: 12 }}>
        <TextInput label="Student name" value={form.sname ?? ''}
          onChange={e => setForm({ ...form, sname: e.target.value })} />
        <TextInput label="Mobile" value={form.mobile ?? ''}
          onChange={e => setForm({ ...form, mobile: e.target.value })} />
        <Select label="Program" data={programs.map(p => ({ value: p.id, label: p.name }))}
          value={form.programId ?? null}
          onChange={(v: string | null) => setForm({ ...form, programId: v, courseIds: [] })} />
        <NumberInput label="Discount %" min={0} max={100} decimalScale={2} value={form.discount}
          onChange={v => setForm({ ...form, discount: v })} />
      </div>

      {chosenProgram && <>
        <Divider label="Choose courses" labelPosition="left" my="md" />
        <Group>
          {chosenProgram.courses.map(c => (
            <Button key={c.id} size="sm"
              variant={form.courseIds.includes(c.id) ? 'filled' : 'light'}
              onClick={() => setForm({
                ...form,
                courseIds: form.courseIds.includes(c.id)
                  ? form.courseIds.filter(x => x !== c.id)
                  : [...form.courseIds, c.id]
              })}>
              {c.name} · {money(c.feeAmount)}
            </Button>
          ))}
        </Group>
      </>}

      {duplicates.length > 0 && <Alert color="yellow" mt="sm">
        {duplicates[0].studentName} already has an enrollment in this program. Saving will create another one.
      </Alert>}

      {selectedCourses.length > 0 && <Text mt="sm" fw={500}>
        Total fee {money(previewTotalFee)} · Discount {Number(form.discount || 0)}% = {money(previewDiscount)} · Payable {money(previewPayable)}
      </Text>}

      <Button mt="md" loading={enroll.isPending}
        disabled={!branch || !form.programId || form.courseIds.length === 0}
        onClick={() => enroll.mutateGuarded({
          studentName: form.sname, mobile: form.mobile, branchId: branch?.id,
          programId: form.programId ?? undefined, courseIds: form.courseIds,
          discountPercent: Number(form.discount || 0)
        })}>Save admission</Button>
    </Paper>

    {preview && (() => {
      // Display-only split of the one rounded total discount; stored totals are authoritative.
      const shares = allocateDiscount(preview.courses.map(c => c.feeAmount), preview.discountAmount)
      return <Paper p="md" withBorder radius="md">
        <Title order={5}>Preview - {preview.studentName}</Title>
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
