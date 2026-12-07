import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { apiFetch, apiFetchWithHeaders } from '../lib/api'
import type {
  Branch, BranchDueReport, CollectionReport, Program, Receipt, StudentDetail, StudentSummary,
} from '../lib/types'

export const queryKeys = {
  branches: ['branches'] as const,
  programs: ['programs'] as const,
  studentsAll: ['students'] as const,
  students: (search: string) => ['students', search] as const,
  student: (id: string) => ['student', id] as const,
  collection: (branchId: string, date: string) => ['collection', branchId, date] as const,
  dues: (branchId: string) => ['dues', branchId] as const,
  receipt: (receiptNo: string) => ['receipt', receiptNo] as const,
}

export const useBranches = () =>
  useQuery({ queryKey: queryKeys.branches, queryFn: () => apiFetch<Branch[]>('/branches') })

export const usePrograms = () =>
  useQuery({ queryKey: queryKeys.programs, queryFn: () => apiFetch<Program[]>('/programs') })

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

export const useStudent = (studentId: string) =>
  useQuery({
    queryKey: queryKeys.student(studentId),
    queryFn: () => apiFetch<StudentDetail>(`/students/${studentId}`),
    enabled: studentId.length > 0,
  })

export const useCollection = (branchId: string | undefined, date: string, enabled: boolean) =>
  useQuery({
    queryKey: queryKeys.collection(branchId ?? '', date),
    queryFn: () => apiFetch<CollectionReport>(`/branches/${branchId}/collections?date=${date}`),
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
