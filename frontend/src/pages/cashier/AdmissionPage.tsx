import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  Alert, Button, Divider, Grid, Group, NumberInput, Paper, Select, SimpleGrid, Text, TextInput, Title,
} from '@mantine/core'
import { IconCheck, IconReceipt, IconUserPlus } from '@tabler/icons-react'
import { apiFetch, friendlyMessage, money } from '../../lib/api'
import { discountAmount } from '../../lib/money'
import { useLedger } from '../../context/LedgerContext'
import { queryKeys, useAllPrograms, useStudents } from '../../hooks/queries'
import { useGuardedMutation } from '../../hooks/useGuardedMutation'
import CourseBreakdown from '../../components/CourseBreakdown'
import EmptyState from '../../components/EmptyState'
import PageHeader from '../../components/PageHeader'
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
  const programsQ = useAllPrograms()
  const programs = programsQ.data ?? []
  const qc = useQueryClient()
  const [form, setForm] = useState<AdmissionForm>({ discount: 0, courseIds: [] })
  const [preview, setPreview] = useState<Enrollment | null>(null)
  const chosenProgram = programs.find(p => p.id === form.programId)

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

  // Live money summary before saving; the server recomputes and is authoritative.
  const selectedCourses = chosenProgram?.courses.filter(c => form.courseIds.includes(c.id)) ?? []
  const previewTotalFee = selectedCourses.reduce((a, c) => a + c.feeAmount, 0)
  const previewDiscount = discountAmount(previewTotalFee, Number(form.discount || 0))
  const previewPayable = previewTotalFee - previewDiscount

  // Warn (do not block) if this person already has an enrollment in this program.
  const mobile = form.mobile?.trim() ?? ''
  const sameMobileQ = useStudents(mobile, 1, 5, mobile.length >= 6)
  const duplicates = chosenProgram
    ? (sameMobileQ.data?.items ?? []).filter(s => s.programName === chosenProgram.name)
    : []

  const toggleCourse = (id: string) => setForm({
    ...form,
    courseIds: form.courseIds.includes(id) ? form.courseIds.filter(x => x !== id) : [...form.courseIds, id],
  })

  return <>
    <PageHeader title="Admission" subtitle="Enroll a student, choose courses and apply a discount." />

    <Grid gutter="lg">
      <Grid.Col span={{ base: 12, lg: 7 }}>
        <Paper p="lg">
          <Title order={5} mb="md">Student details</Title>
          {programsQ.isError && <Alert color="red" mb="sm">{friendlyMessage(programsQ.error)}</Alert>}
          {!programsQ.isPending && programs.length === 0 &&
            <Text size="sm" c="dimmed" mb="sm">No programs yet. Create one in Admin first.</Text>}

          <SimpleGrid cols={{ base: 1, sm: 2 }}>
            <TextInput label="Student name" placeholder="Full name" value={form.sname ?? ''}
              onChange={e => setForm({ ...form, sname: e.target.value })} />
            <TextInput label="Mobile" placeholder="01XXXXXXXXX" value={form.mobile ?? ''}
              onChange={e => setForm({ ...form, mobile: e.target.value })} />
            <Select label="Program" placeholder="Choose a program"
              data={programs.map(p => ({ value: p.id, label: p.name }))}
              value={form.programId ?? null}
              onChange={(v: string | null) => setForm({ ...form, programId: v, courseIds: [] })} />
            <NumberInput label="Discount %" min={0} max={100} decimalScale={2} value={form.discount}
              onChange={v => setForm({ ...form, discount: v })} />
          </SimpleGrid>

          {chosenProgram && <>
            <Divider label="Courses" labelPosition="left" my="md" />
            <Group>
              {chosenProgram.courses.map(c => (
                <Button key={c.id} size="sm"
                  variant={form.courseIds.includes(c.id) ? 'filled' : 'default'}
                  leftSection={form.courseIds.includes(c.id) ? <IconCheck size={15} /> : undefined}
                  onClick={() => toggleCourse(c.id)}>
                  {c.name} · {money(c.feeAmount)}
                </Button>
              ))}
            </Group>
          </>}

          {duplicates.length > 0 && <Alert color="yellow" mt="md" title="Possible duplicate">
            {duplicates[0].studentName} already has an enrollment in this program. Saving will create another one.
          </Alert>}

          {selectedCourses.length > 0 && <Paper withBorder bg="var(--mantine-color-gray-0)" p="md" mt="md" radius="md">
            <Group justify="space-between"><Text size="sm" c="dimmed">Total fee</Text><Text className="num">{money(previewTotalFee)}</Text></Group>
            <Group justify="space-between"><Text size="sm" c="dimmed">Discount {Number(form.discount || 0)}%</Text><Text className="num">-{money(previewDiscount)}</Text></Group>
            <Divider my={6} />
            <Group justify="space-between"><Text fw={600}>Payable</Text><Text fw={700} className="num">{money(previewPayable)}</Text></Group>
          </Paper>}

          <Button mt="lg" leftSection={<IconUserPlus size={16} />} loading={enroll.isPending}
            disabled={!branch || !form.programId || form.courseIds.length === 0}
            onClick={() => enroll.mutateGuarded({
              studentName: form.sname, mobile: form.mobile, branchId: branch?.id,
              programId: form.programId ?? undefined, courseIds: form.courseIds,
              discountPercent: Number(form.discount || 0)
            })}>Save admission</Button>
        </Paper>
      </Grid.Col>

      <Grid.Col span={{ base: 12, lg: 5 }}>
        {preview ? <Paper p="lg">
          <Title order={5}>Preview - {preview.studentName}</Title>
          <Text size="sm" c="dimmed" mb="xs">{preview.mobile} · {preview.programName}</Text>
          <CourseBreakdown courses={preview.courses} totalFee={preview.totalFee}
            discountPercent={preview.discountPercent} discountAmount={preview.discountAmount}
            totalPayable={preview.totalPayable} />
          <Divider my="md" />
          <Group justify="space-between" align="center">
            <Text c="dimmed">Payable</Text>
            <Text fw={700} size="xl" className="num">{money(preview.totalPayable)}</Text>
          </Group>
        </Paper> : <Paper p="lg" h="100%">
          <EmptyState icon={<IconReceipt size={22} />} title="No admission saved yet"
            description="Fill the form and save to see the course-wise fee, discount and payable." />
        </Paper>}
      </Grid.Col>
    </Grid>
  </>
}
