import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { apiFetch, apiFetchWithHeaders } from '../lib/api'
import type {
  Branch, BranchDueReport, CollectionReport, Program, Receipt, StudentDetail, StudentSummary,
} from '../lib/types'

export interface RowPaging {
  paymentsPage?: number
  paymentsPageSize?: number
  reversalsPage?: number
  reversalsPageSize?: number
}

const studentBase = (id: string) => ['student', id] as const

export const queryKeys = {
  branches: ['branches'] as const,
  programsAll: ['programs'] as const,
  programsPage: (page: number, pageSize: number) => ['programs', 'page', page, pageSize] as const,
  studentsAll: ['students'] as const,
  students: (search: string) => ['students', search] as const,
  studentBase,
  student: (id: string, page?: number, pageSize?: number) => [...studentBase(id), page ?? null, pageSize ?? null] as const,
  collection: (branchId: string, date: string, paging: RowPaging = {}) => ['collection', branchId, date, paging] as const,
  dues: (branchId: string) => ['dues', branchId] as const,
  receipt: (receiptNo: string) => ['receipt', receiptNo] as const,
}

const pagingParams = (paging: RowPaging): URLSearchParams => {
  const params = new URLSearchParams()
  if (paging.paymentsPage) params.set('paymentsPage', String(paging.paymentsPage))
  if (paging.paymentsPageSize) params.set('paymentsPageSize', String(paging.paymentsPageSize))
  if (paging.reversalsPage) params.set('reversalsPage', String(paging.reversalsPage))
  if (paging.reversalsPageSize) params.set('reversalsPageSize', String(paging.reversalsPageSize))
  return params
}

export const useBranches = () =>
  useQuery({ queryKey: queryKeys.branches, queryFn: () => apiFetch<Branch[]>('/branches') })

/** Every program, for dropdowns. */
export const useAllPrograms = () =>
  useQuery({ queryKey: queryKeys.programsAll, queryFn: () => apiFetch<Program[]>('/programs') })

/** One server page of programs, for the admin list. */
export const useProgramsPage = (page: number, pageSize: number) =>
  useQuery({
    queryKey: queryKeys.programsPage(page, pageSize),
    queryFn: async () => {
      const res = await apiFetchWithHeaders<Program[]>(`/programs?page=${page}&pageSize=${pageSize}`)
      return { items: res.data, total: Number(res.headers.get('X-Total-Count') ?? res.data.length) }
    },
    placeholderData: keepPreviousData,
  })

export const useStudents = (search: string, page = 1, pageSize = 20, enabled = true) =>
  useQuery({
    queryKey: [...queryKeys.students(search), page, pageSize],
    queryFn: async () => {
      const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
      if (search) params.set('search', search)
      const res = await apiFetchWithHeaders<StudentSummary[]>('/students?' + params.toString())
      return { items: res.data, total: Number(res.headers.get('X-Total-Count') ?? res.data.length) }
    },
    placeholderData: keepPreviousData,
    enabled,
  })

export type StudentAccount = StudentDetail & { paymentsTotal: number }

export const useStudent = (studentId: string, paymentsPage = 1, paymentsPageSize = 10) =>
  useQuery({
    queryKey: queryKeys.student(studentId, paymentsPage, paymentsPageSize),
    queryFn: async () => {
      const res = await apiFetchWithHeaders<StudentDetail>(
        `/students/${studentId}?paymentsPage=${paymentsPage}&paymentsPageSize=${paymentsPageSize}`)
      return {
        ...res.data,
        paymentsTotal: Number(res.headers.get('X-Payments-Total-Count') ?? res.data.payments.length),
      } as StudentAccount
    },
    placeholderData: keepPreviousData,
    enabled: studentId.length > 0,
  })

export const useCollection = (branchId: string | undefined, date: string, enabled: boolean, paging: RowPaging = {}) =>
  useQuery({
    queryKey: queryKeys.collection(branchId ?? '', date, paging),
    queryFn: () => {
      const params = pagingParams(paging)
      params.set('date', date)
      return apiFetch<CollectionReport>(`/branches/${branchId}/collections?${params.toString()}`)
    },
    placeholderData: keepPreviousData,
    enabled: enabled && !!branchId,
  })

export const useDues = (branchId: string | undefined, enabled: boolean) =>
  useQuery({
    queryKey: queryKeys.dues(branchId ?? ''),
    queryFn: () => apiFetch<BranchDueReport>(`/branches/${branchId}/dues`),
    enabled: enabled && !!branchId,
  })

export const useReceipt = (receiptNo: string | undefined) =>
  useQuery({
    queryKey: queryKeys.receipt(receiptNo ?? ''),
    queryFn: () => apiFetch<Receipt>(`/receipts/${encodeURIComponent(receiptNo ?? '')}`),
    enabled: !!receiptNo,
    retry: false,
  })
