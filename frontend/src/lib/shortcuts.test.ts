import { describe, expect, it } from 'vitest'
import { pathForShortcut } from './shortcuts.js'

describe('keyboard shortcuts', () => {
  it('maps Alt+number to routes', () => {
    expect(pathForShortcut('1')).toBe('/')
    expect(pathForShortcut('2')).toBe('/students')
    expect(pathForShortcut('4')).toBe('/dashboard')
    expect(pathForShortcut('5')).toBe('/admin')
    expect(pathForShortcut('6')).toBe('/admin/dashboard')
  })

  it('ignores unknown keys', () => {
    expect(pathForShortcut('9')).toBeNull()
    expect(pathForShortcut('a')).toBeNull()
  })
})
