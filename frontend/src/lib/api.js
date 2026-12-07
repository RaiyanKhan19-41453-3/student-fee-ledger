import { bdTime } from './time.js'

export { bdTime } from './time.js'
export const API_BASE = (import.meta.env.VITE_API_URL || 'http://localhost:8080').replace(/\/$/, '')

const BRANCH_KEY = 'ledger.branch'

export function getBranch() {
  try { return JSON.parse(localStorage.getItem(BRANCH_KEY) || 'null') } catch { return null }
}
export function setBranch(b) { localStorage.setItem(BRANCH_KEY, JSON.stringify(b)) }

export const money = n => 'TK ' + Number(n).toLocaleString('en-US')

export function friendlyMessage(err) {
  if (err?.code === 'OVERPAYMENT') return 'Amount exceeds the student’s due.'
  if (err?.code === 'ALREADY_REVERSED') return 'This payment was already reversed.'
  if (err?.code === 'NOT_FOUND') return 'The record could not be found.'
  if (err?.code === 'DUPLICATE_CODE') return 'A branch with this code already exists.'
  if (err?.code === 'DUPLICATE_PROGRAM') return 'A program with this name already exists.'
  if (err?.code === 'NETWORK') return 'Cannot reach the server. Check the backend URL and try again.'
  if (err?.status >= 500) return 'Server error. Please try again in a moment.'
  if (err?.code === 'VALIDATION' || err?.code === 'INVALID_INPUT' || err?.code === 'INVALID_DATE')
    return 'Please check your input: ' + (err.message || 'a field is invalid.')
  return err?.message || 'Something went wrong. Please try again.'
}

function extractError(data, status) {
  // ASP.NET Core model validation returns { errors: { field: [messages] } },
  // not { error, message }. Surface the first real message to the cashier.
  const fields = data?.errors
  const fieldMessage = fields && Object.values(fields).flat()[0]
  const message = data?.message || fieldMessage || data?.title || `Request failed (${status})`
  const code = data?.error || (fields ? 'VALIDATION' : `HTTP_${status}`)
  const e = new Error(message)
  e.code = code
  e.status = status
  return e
}

export const newIdempotencyKey = () =>
  globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`

export async function apiFetch(path, { method = 'GET', body, branchId, idempotencyKey } = {}) {
  const headers = { 'Content-Type': 'application/json' }
  if (branchId) headers['X-Branch-Id'] = branchId
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey
  let res
  try {
    res = await fetch(`${API_BASE}${path}`, {
      method, headers, body: body ? JSON.stringify(body) : undefined
    })
  } catch {
    const e = new Error('Network error')
    e.code = 'NETWORK'
    throw e
  }
  if (res.status === 204) return null
  const text = await res.text()
  let data = null
  try { data = text ? JSON.parse(text) : null } catch { data = null }
  if (!res.ok) throw extractError(data, res.status)
  return data
}
