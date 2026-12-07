import type { Branch, ErrorBody } from './types'

export { bdTime } from './time'

// Runtime config (Kubernetes ConfigMap) wins over the build-time value.
const runtimeApiUrl = typeof window !== 'undefined' ? window.__API_URL__ : undefined
export const API_BASE: string = (runtimeApiUrl || import.meta.env.VITE_API_URL || 'http://localhost:8080').replace(/\/$/, '')

const BRANCH_KEY = 'ledger.branch'

export function getBranch(): Branch | null {
  try {
    return JSON.parse(localStorage.getItem(BRANCH_KEY) || 'null') as Branch | null
  } catch {
    return null
  }
}

export function setBranch(b: Branch | null): void {
  localStorage.setItem(BRANCH_KEY, JSON.stringify(b))
}

export const money = (n: number): string => 'TK ' + Number(n).toLocaleString('en-US')

export class ApiError extends Error {
  code: string
  status?: number

  constructor(message: string, code: string, status?: number) {
    super(message)
    this.name = 'ApiError'
    this.code = code
    this.status = status
  }
}

export function friendlyMessage(err: unknown): string {
  const e = err as Partial<ApiError> | null | undefined
  if (!e || typeof e !== 'object') return 'Something went wrong. Please try again.'
  switch (e.code) {
    case 'OVERPAYMENT': return 'Amount exceeds the student’s due.'
    case 'ALREADY_REVERSED': return 'This payment was already reversed.'
    case 'NOT_FOUND': return 'The record could not be found.'
    case 'DUPLICATE_CODE': return 'A branch with this code already exists.'
    case 'DUPLICATE_PROGRAM': return 'A program with this name already exists.'
    case 'IDEMPOTENCY_KEY_REUSED': return 'This request key was already used for another student.'
    case 'NETWORK': return 'Cannot reach the server. Check the backend URL and try again.'
    case 'VALIDATION':
    case 'INVALID_INPUT':
    case 'INVALID_DATE':
      return 'Please check your input: ' + (e.message || 'a field is invalid.')
    default:
      if (e.status && e.status >= 500) return 'Server error. Please try again in a moment.'
      return e.message || 'Something went wrong. Please try again.'
  }
}

function extractError(data: ErrorBody | null, status: number): ApiError {
  const fieldMessage = data?.errors ? Object.values(data.errors).flat()[0] : undefined
  const message = data?.message || fieldMessage || data?.title || `Request failed (${status})`
  const code = data?.error || (data?.errors ? 'VALIDATION' : `HTTP_${status}`)
  return new ApiError(message, code, status)
}

export interface ApiOptions {
  method?: 'GET' | 'POST' | 'PATCH' | 'PUT' | 'DELETE'
  body?: unknown
  branchId?: string
  idempotencyKey?: string
}

export interface ApiResponse<T> {
  data: T
  headers: Headers
}

async function request<T>(path: string, { method = 'GET', body, branchId, idempotencyKey }: ApiOptions = {}): Promise<ApiResponse<T>> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json' }
  if (branchId) headers['X-Branch-Id'] = branchId
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey

  let res: Response
  try {
    res = await fetch(`${API_BASE}${path}`, {
      method, headers, body: body === undefined ? undefined : JSON.stringify(body)
    })
  } catch {
    throw new ApiError('Network error', 'NETWORK')
  }
  if (res.status === 204) return { data: null as T, headers: res.headers }
  const text = await res.text()
  let data: unknown = null
  try { data = text ? JSON.parse(text) : null } catch { data = null }
  if (!res.ok) throw extractError(data as ErrorBody | null, res.status)
  return { data: data as T, headers: res.headers }
}

export async function apiFetch<T>(path: string, opts: ApiOptions = {}): Promise<T> {
  return (await request<T>(path, opts)).data
}

export async function apiFetchWithHeaders<T>(path: string, opts: ApiOptions = {}): Promise<ApiResponse<T>> {
  return request<T>(path, opts)
}

export const newIdempotencyKey = (): string =>
  globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`
