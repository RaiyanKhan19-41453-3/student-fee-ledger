export const API_BASE = (import.meta.env.VITE_API_URL || 'http://localhost:8080').replace(/\/$/, '')

const BRANCH_KEY = 'ledger.branch'

export function getBranch() {
  try { return JSON.parse(localStorage.getItem(BRANCH_KEY) || 'null') } catch { return null }
}
export function setBranch(b) { localStorage.setItem(BRANCH_KEY, JSON.stringify(b)) }

// Bangladesh is permanently UTC+6. Format instants as Dhaka wall-clock,
// independent of the cashier's computer timezone.
export function bdTime(iso) {
  if (!iso) return '-'
  return new Date(new Date(iso).getTime() + 6 * 3600 * 1000).toISOString().slice(0, 16).replace('T', ' ')
}
export const money = n => 'TK ' + Number(n).toLocaleString('en-US')

export function friendlyMessage(err) {
  if (err?.code === 'OVERPAYMENT') return 'Amount exceeds the student’s due.'
  if (err?.code === 'ALREADY_REVERSED') return 'This payment was already reversed.'
  if (err?.code === 'NOT_FOUND') return 'The record could not be found.'
  if (err?.code === 'INVALID_INPUT' || err?.code === 'INVALID_DATE') return err.message
  if (err?.code === 'NETWORK') return 'Cannot reach the server. Check the backend URL.'
  if (err?.status >= 500) return 'Server error. Please try again in a moment.'
  return err?.message || 'Something went wrong. Please try again.'
}

export async function apiFetch(path, { method = 'GET', body, branchId } = {}) {
  const headers = { 'Content-Type': 'application/json' }
  if (branchId) headers['X-Branch-Id'] = branchId
  let res
  try { res = await fetch(`${API_BASE}${path}`, { method, headers, body: body ? JSON.stringify(body) : undefined }) }
  catch {
    const e = new Error('Network error'); e.code = 'NETWORK'; throw e
  }
  if (res.status === 204) return null
  const text = await res.text()
  let data = null
  try { data = text ? JSON.parse(text) : null } catch { data = null }
  if (!res.ok) {
    const e = new Error(data?.message || `Request failed (${res.status})`)
    e.code = data?.error || `HTTP_${res.status}`
    e.status = res.status
    throw e
  }
  return data
}
