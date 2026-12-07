import { createContext, useCallback, useContext, useState, type ReactNode } from 'react'
import { getBranch, setBranch as persistBranch } from '../lib/api'
import type { Branch } from '../lib/types'

export interface LedgerContextValue {
  branch: Branch | null
  selectBranch: (branch: Branch | null) => void
  err: string
  notice: string
  setErr: (message: string) => void
  setNotice: (message: string) => void
}

const LedgerContext = createContext<LedgerContextValue | null>(null)

export function useLedger(): LedgerContextValue {
  const ctx = useContext(LedgerContext)
  if (!ctx) throw new Error('useLedger must be used inside LedgerProvider')
  return ctx
}

/** Shared UI state only: the cashier's branch and the global banner messages.
 *  Server data lives in TanStack Query; page drafts stay local to each page. */
export function LedgerProvider({ children }: { children: ReactNode }) {
  const [branch, setBranch] = useState<Branch | null>(getBranch)
  const [err, setErr] = useState('')
  const [notice, setNotice] = useState('')

  const selectBranch = useCallback((b: Branch | null) => {
    setBranch(b)
    persistBranch(b)
  }, [])

  return (
    <LedgerContext.Provider value={{ branch, selectBranch, err, notice, setErr, setNotice }}>
      {children}
    </LedgerContext.Provider>
  )
}
