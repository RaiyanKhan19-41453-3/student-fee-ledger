export interface Shortcut {
  keys: string
  label: string
  path: string
}

/** Alt+number navigation. Kept as data so it can be tested and documented. */
export const SHORTCUTS: Shortcut[] = [
  { keys: 'Alt+1', label: 'Admission', path: '/' },
  { keys: 'Alt+2', label: 'Students', path: '/students' },
  { keys: 'Alt+3', label: 'Daily collection', path: '/collection' },
  { keys: 'Alt+4', label: 'Dashboard', path: '/admin/dashboard' },
  { keys: 'Alt+5', label: 'Admin', path: '/admin' },
]

export function pathForShortcut(key: string): string | null {
  return SHORTCUTS.find(s => s.keys === `Alt+${key}`)?.path ?? null
}
