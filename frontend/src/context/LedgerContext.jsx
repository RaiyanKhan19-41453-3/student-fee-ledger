import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import { apiFetch, friendlyMessage, getBranch, setBranch as persistBranch } from '../lib/api.js'

const LedgerContext = createContext(null)
export const useLedger = () => useContext(LedgerContext)

/**
 * Shared app state: the cashier's selected branch, setup data (branches and
 * programs), and the single in-flight action lock + error/notice banner.
 * Each routed page keeps its own form state, so screens cannot contaminate
 * each other's drafts.
 */
export function LedgerProvider({ children }) {
  const [branch, setBranch] = useState(getBranch())
  const [branches, setBranches] = useState([])
  const [programs, setPrograms] = useState([])
  const [busy, setBusy] = useState(false)
  const [err, setErr] = useState('')
  const [notice, setNotice] = useState('')
  const actionLock = useRef(false)

  const refreshSetup = useCallback(async () => {
    const [b, p] = await Promise.all([apiFetch('/branches'), apiFetch('/programs')])
    setBranches(b)
    setPrograms(p)
    // A branch remembered in localStorage may no longer exist (DB reset).
    // With no branches at all, clear it rather than keeping a phantom selection.
    setBranch(prev => {
      if (!b.length) {
        if (prev) persistBranch(null)
        return null
      }
      if (b.some(x => x.id === prev?.id)) return prev
      persistBranch(b[0])
      return b[0]
    })
  }, [])

  useEffect(() => {
    refreshSetup().catch(e => setErr(friendlyMessage(e)))
  }, [refreshSetup])

  const selectBranch = b => {
    setBranch(b)
    persistBranch(b)
  }

  async function run(fn, ok) {
    // Synchronous ref lock: a fast second click cannot start a second request.
    if (actionLock.current) return false
    actionLock.current = true
    setBusy(true); setErr(''); setNotice('')
    try {
      await fn()
      if (ok) setNotice(ok)
      return true
    } catch (e) {
      setErr(friendlyMessage(e))
      return false
    } finally {
      actionLock.current = false
      setBusy(false)
    }
  }

  return (
    <LedgerContext.Provider value={{
      branch, branches, programs, selectBranch, refreshSetup,
      busy, err, notice, setErr, setNotice, run
    }}>{children}</LedgerContext.Provider>
  )
}
