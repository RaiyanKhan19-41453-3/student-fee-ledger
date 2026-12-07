import { describe, expect, it } from 'vitest'
import { reconcileBranch } from './branch.js'

const b1 = { id: 'b1', code: '01', name: 'One' }
const b2 = { id: 'b2', code: '02', name: 'Two' }

describe('remembered branch reconciliation', () => {
  it('keeps the selection while the list is not loaded (pending or failed)', () => {
    expect(reconcileBranch(b1, [], false)).toEqual({ action: 'keep' })
    expect(reconcileBranch(b1, [b2], false)).toEqual({ action: 'keep' })
  })

  it('clears a selection only when a successful load has no branches', () => {
    expect(reconcileBranch(b1, [], true)).toEqual({ action: 'clear' })
    expect(reconcileBranch(null, [], true)).toEqual({ action: 'keep' })
  })

  it('keeps a branch that still exists', () => {
    expect(reconcileBranch(b2, [b1, b2], true)).toEqual({ action: 'keep' })
  })

  it('selects the first branch when the remembered one is gone', () => {
    expect(reconcileBranch(b2, [b1], true)).toEqual({ action: 'select', branch: b1 })
    expect(reconcileBranch(null, [b1], true)).toEqual({ action: 'select', branch: b1 })
  })
})
