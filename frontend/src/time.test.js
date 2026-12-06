import { describe, expect, it } from 'vitest'
import { bdTime, dhakaToday, dhakaLocalToUtc } from './time.js'

describe('Bangladesh time handling', () => {
  it('formats a UTC instant as Dhaka wall clock', () => {
    expect(bdTime('2026-12-06T14:30:00Z')).toBe('2026-12-06 20:30')
    expect(bdTime('2026-12-05T18:00:00Z')).toBe('2026-12-06 00:00')
    expect(bdTime(null)).toBe('-')
  })

  it('treats the datetime-local input as Dhaka time, not browser time', () => {
    expect(dhakaLocalToUtc('2026-12-06T20:30')).toBe('2026-12-06T14:30:00.000Z')
    expect(dhakaLocalToUtc('2026-12-06T00:00')).toBe('2026-12-05T18:00:00.000Z')
    expect(dhakaLocalToUtc('')).toBeUndefined()
  })

  it('round-trips typed input back to the same Dhaka display', () => {
    expect(bdTime(dhakaLocalToUtc('2027-01-01T08:05'))).toBe('2027-01-01 08:05')
  })

  it('produces a well-formed Dhaka calendar date for the default report day', () => {
    expect(dhakaToday()).toMatch(/^\d{4}-\d{2}-\d{2}$/)
  })
})
