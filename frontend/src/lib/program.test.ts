import { describe, expect, it } from 'vitest'
import { draftToCourses } from './program.js'

describe('new-program course draft', () => {
  it('converts complete rows and trims names', () => {
    expect(draftToCourses([{ name: ' Frontend ', fee: 5000 }, { name: 'Backend', fee: '6000' }]))
      .toEqual([{ name: 'Frontend', feeAmount: 5000 }, { name: 'Backend', feeAmount: 6000 }])
  })

  it('accepts a deliberate zero fee (free course)', () => {
    expect(draftToCourses([{ name: 'Free Intro', fee: 0 }]))
      .toEqual([{ name: 'Free Intro', feeAmount: 0 }])
  })

  it('rejects an empty draft', () => {
    expect(draftToCourses([])).toBeNull()
    expect(draftToCourses(undefined)).toBeNull()
  })

  it('rejects a row without a name or a valid fee', () => {
    expect(draftToCourses([{ name: '', fee: 100 }])).toBeNull()
    expect(draftToCourses([{ name: 'Frontend', fee: '' }])).toBeNull()
    expect(draftToCourses([{ name: 'Frontend', fee: ' ' }])).toBeNull()
    expect(draftToCourses([{ name: 'Frontend', fee: 10.5 }])).toBeNull()
    expect(draftToCourses([{ name: 'Frontend', fee: -5 }])).toBeNull()
  })

  it('rejects duplicate course names (case-insensitive)', () => {
    expect(draftToCourses([{ name: 'Frontend', fee: 100 }, { name: 'frontend', fee: 200 }])).toBeNull()
  })
})
