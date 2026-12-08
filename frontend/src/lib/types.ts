// Shapes returned by the backend API.

export interface Branch {
  id: string
  code: string
  name: string
}

export interface Course {
  id: string
  name: string
  feeAmount: number
  updatedAt: string
}

export interface Program {
  id: string
  name: string
  courses: Course[]
}

export interface EnrollmentCourse {
  courseId: string
  courseName: string
  feeAmount: number
}

export interface Enrollment {
  id: string
  studentName: string
  mobile: string
  branchId: string
  branchName: string
  programId: string
  programName: string
  discountPercent: number
  totalFee: number
  discountAmount: number
  totalPayable: number
  totalPaid: number
  due: number
  createdAt: string
  courses: EnrollmentCourse[]
}

export interface StudentSummary {
  id: string
  studentName: string
  mobile: string
  programName: string
  totalPayable: number
  totalPaid: number
  due: number
}

export interface Payment {
  id: string
  enrollmentId: string
  branchId: string
  amount: number
  receivedAt: string
  receiptNo: string
  isReversed: boolean
}

export interface Reversal {
  id: string
  paymentId: string
  reason: string
  reversedAt: string
}

export interface StudentDetail {
  enrollment: Enrollment
  payments: Payment[]
  reversals: Reversal[]
}

export interface CollectionPayment {
  receiptNo: string
  studentName: string
  amount: number
  receivedAt: string
}

export interface CollectionReversal {
  receiptNo: string
  studentName: string
  amount: number
  reversedAt: string
  reason: string
}

export interface CollectionReport {
  branchId: string
  date: string
  timeZone: string
  totalCollected: number
  totalReversed: number
  net: number
  payments: CollectionPayment[]
  reversals: CollectionReversal[]
  paymentTotal: number
  reversalTotal: number
}

export interface ProgramDue {
  programId: string
  programName: string
  due: number
  enrollments: number
}

export interface BranchDueReport {
  branchId: string
  branchName: string
  totalDue: number
  byProgram: ProgramDue[]
}

export interface Receipt {
  paymentId: string
  enrollmentId: string
  receiptNo: string
  studentName: string
  mobile: string
  programName: string
  branchName: string
  branchCode: string
  amount: number
  receivedAt: string
  isReversed: boolean
  reversalReason: string | null
  reversedAt: string | null
}

/** Error bodies: our API uses { error, message }; ASP.NET fallbacks use title/errors. */
export interface ErrorBody {
  error?: string
  message?: string
  title?: string
  errors?: Record<string, string[]>
}
