// @vitest-environment jsdom
import { MantineProvider } from '@mantine/core'
import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import CourseBreakdown from './CourseBreakdown'
import type { EnrollmentCourse } from '../lib/types'

const wrap = (ui: React.ReactNode) => render(<MantineProvider>{ui}</MantineProvider>)

describe('CourseBreakdown', () => {
  it('renders course rows and totals with the stored rounded discount', () => {
    const courses: EnrollmentCourse[] = [
      { courseId: 'c1', courseName: 'Frontend', feeAmount: 1000 },
      { courseId: 'c2', courseName: 'Backend', feeAmount: 2000 },
    ]
    wrap(<CourseBreakdown courses={courses} totalFee={3000} discountPercent={10}
      discountAmount={300} totalPayable={2700} />)

    expect(screen.getByText('Frontend')).toBeInTheDocument()
    expect(screen.getByText('Backend')).toBeInTheDocument()
    // 300 split 100/200 by largest remainder
    expect(screen.getByText('-TK 100')).toBeInTheDocument()
    expect(screen.getByText('-TK 200')).toBeInTheDocument()
    expect(screen.getByText('TK 900')).toBeInTheDocument()
    expect(screen.getByText('TK 1,800')).toBeInTheDocument()
    // totals row
    expect(screen.getByText('TK 3,000')).toBeInTheDocument()
    expect(screen.getByText('-TK 300')).toBeInTheDocument()
    expect(screen.getByText('TK 2,700')).toBeInTheDocument()
  })

  it('per-course displayed discounts sum exactly to the total discount', () => {
    const courses: EnrollmentCourse[] = [
      { courseId: 'c1', courseName: 'A', feeAmount: 333 },
      { courseId: 'c2', courseName: 'B', feeAmount: 333 },
      { courseId: 'c3', courseName: 'C', feeAmount: 334 },
    ]
    wrap(<CourseBreakdown courses={courses} totalFee={1000} discountPercent={10}
      discountAmount={100} totalPayable={900} />)

    // largest-remainder split of 100 over 333/333/334 is 33/33/34
    expect(screen.getAllByText('-TK 33')).toHaveLength(2)
    expect(screen.getByText('-TK 34')).toBeInTheDocument()
    expect(screen.getByText('-TK 100')).toBeInTheDocument()
  })
})
