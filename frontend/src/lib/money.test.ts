import { describe, expect, it } from 'vitest'
import { allocateDiscount, discountAmount } from './money.js'

const sum = (a: number[]): number => a.reduce((x, y) => x + y, 0)

describe('half-up discount preview', () => {
  it('matches the brief examples', () => {
    expect(discountAmount(1000, 8.75)).toBe(88)   // 87.5 rounds up
    expect(discountAmount(1001, 50)).toBe(501)    // 500.5 rounds up
    expect(discountAmount(3000, 15)).toBe(450)
    expect(discountAmount(1000, 0)).toBe(0)
    expect(discountAmount(1000, 100)).toBe(1000)
  })
})

describe('course-wise discount allocation (display only)', () => {
  it('always sums exactly to the rounded total discount', () => {
    const cases: Array<[number[], number]> = [
      [[1000, 2000, 4000], 875],
      [[1000], 88],          // 87.5 rounded to 88 upstream
      [[333, 333, 334], 100],
      [[1000, 1000, 1000], 1],
      [[5000, 6000, 4000], 1650],
    ]
    for (const [fees, discount] of cases) {
      expect(sum(allocateDiscount(fees, discount))).toBe(discount)
    }
  })

  it('never gives a course more discount than its fee', () => {
    const fees = [333, 333, 334]
    for (const d of [0, 1, 99, 500, 1000]) {
      const shares = allocateDiscount(fees, d)
      shares.forEach((s, i) => expect(s).toBeLessThanOrEqual(fees[i]))
    }
  })

  it('100% discount equals the fees exactly', () => {
    expect(allocateDiscount([1000, 2000], 3000)).toEqual([1000, 2000])
  })

  it('is deterministic for ties', () => {
    expect(allocateDiscount([1000, 1000], 1)).toEqual([1, 0])
    expect(allocateDiscount([1000, 1000], 1)).toEqual([1, 0])
  })

  it('handles zero discount and empty input', () => {
    expect(allocateDiscount([1000, 2000], 0)).toEqual([0, 0])
    expect(allocateDiscount([], 100)).toEqual([])
  })
})
