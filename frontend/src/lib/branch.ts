import type { Branch } from './types.js'

export type BranchDecision =
  | { action: 'keep' }
  | { action: 'clear' }
  | { action: 'select'; branch: Branch }

/**
 * Decide what to do with the remembered branch after a branch-list load.
 * `loaded` must be false while the request is pending or failed: a temporary
 * server outage must never wipe the cashier's selection.
 */
export function reconcileBranch(current: Branch | null, branches: Branch[], loaded: boolean): BranchDecision {
  if (!loaded) return { action: 'keep' }
  if (!branches.length) return current ? { action: 'clear' } : { action: 'keep' }
  if (current && branches.some(b => b.id === current.id)) return { action: 'keep' }
  return { action: 'select', branch: branches[0] }
}
