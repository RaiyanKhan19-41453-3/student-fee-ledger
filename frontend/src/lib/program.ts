export interface CourseDraft {
  name: string
  fee: number | string
}

export interface CourseInput {
  name: string
  feeAmount: number
}

/**
 * Validate the "new program" course draft and convert it to the API payload.
 * Returns null when the draft is not saveable (empty, incomplete, bad fee, or
 * duplicate course names) so the caller can disable the save button.
 */
export function draftToCourses(draft: CourseDraft[] | undefined): CourseInput[] | null {
  if (!Array.isArray(draft) || draft.length === 0) return null
  const courses: CourseInput[] = []
  for (const row of draft) {
    const name = (row?.name || '').trim()
    // Empty must not become a free course via Number('') === 0; a deliberate 0 is valid.
    if (!name || row?.fee === '' || row?.fee === undefined || row?.fee === null || String(row.fee).trim() === '') return null
    const fee = Number(row.fee)
    if (!Number.isInteger(fee) || fee < 0) return null
    courses.push({ name, feeAmount: fee })
  }
  const unique = new Set(courses.map(c => c.name.toLowerCase()))
  return unique.size === courses.length ? courses : null
}
