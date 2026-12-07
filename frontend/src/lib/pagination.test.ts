import { describe, expect, it } from 'vitest'
import { paginate } from './pagination.js'

const rows = Array.from({ length: 23 }, (_, i) => i + 1)

describe('pagination', () => {
  it('slices the first, middle and last page', () => {
    expect(paginate(rows, 1, 10).items).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10])
    expect(paginate(rows, 2, 10).items).toEqual([11, 12, 13, 14, 15, 16, 17, 18, 19, 20])
    expect(paginate(rows, 3, 10).items).toEqual([21, 22, 23])
  })

  it('reports range and totals', () => {
    expect(paginate(rows, 3, 10)).toMatchObject({ total: 23, pageCount: 3, page: 3, from: 21, to: 23 })
  })

  it('clamps an out-of-range page', () => {
    expect(paginate(rows, 99, 10).page).toBe(3)
    expect(paginate(rows, 0, 10).page).toBe(1)
  })

  it('handles an empty list', () => {
    expect(paginate([], 1, 10)).toMatchObject({ items: [], total: 0, pageCount: 1, from: 0, to: 0 })
  })
})
