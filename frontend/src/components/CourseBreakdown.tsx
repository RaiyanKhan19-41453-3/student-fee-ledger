import { Table, Text } from '@mantine/core'
import { money } from '../lib/api'
import { allocateDiscount } from '../lib/money'
import ScrollTable from './ScrollTable'
import type { EnrollmentCourse } from '../lib/types'

interface Props {
  courses: EnrollmentCourse[]
  totalFee: number
  discountPercent: number
  discountAmount: number
  totalPayable: number
}

/**
 * Course-wise fee, discount and payable. The discount is the ONE rounded total
 * split for display only (largest remainder), so the rows sum exactly to it.
 */
export default function CourseBreakdown({ courses, totalFee, discountPercent, discountAmount, totalPayable }: Props) {
  const shares = allocateDiscount(courses.map(c => c.feeAmount), discountAmount)
  return <>
    <ScrollTable mt="sm">
      <Table.Thead><Table.Tr>
        <Table.Th>Course</Table.Th><Table.Th>Fee</Table.Th>
        <Table.Th>Discount</Table.Th><Table.Th>Payable</Table.Th>
      </Table.Tr></Table.Thead>
      <Table.Tbody>
        {courses.map((c, i) => (
          <Table.Tr key={c.courseId}>
            <Table.Td>{c.courseName}</Table.Td><Table.Td>{money(c.feeAmount)}</Table.Td>
            <Table.Td>-{money(shares[i])}</Table.Td><Table.Td>{money(c.feeAmount - shares[i])}</Table.Td>
          </Table.Tr>
        ))}
        <Table.Tr>
          <Table.Td fw={700}>Total</Table.Td><Table.Td fw={700}>{money(totalFee)}</Table.Td>
          <Table.Td fw={700}>-{money(discountAmount)}</Table.Td><Table.Td fw={700}>{money(totalPayable)}</Table.Td>
        </Table.Tr>
      </Table.Tbody>
    </ScrollTable>
    <Text mt="sm" size="sm" c="dimmed">
      Discount {discountPercent}% · rounded once on the total (half-up), then split for display only.
    </Text>
  </>
}
