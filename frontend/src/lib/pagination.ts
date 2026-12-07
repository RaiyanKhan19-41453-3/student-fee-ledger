export interface PageResult<T> {
  items: T[]
  page: number
  pageCount: number
  total: number
  from: number
  to: number
}

/** Slice a list into a page, clamping the requested page to the valid range. */
export function paginate<T>(items: T[], page: number, pageSize: number): PageResult<T> {
  const total = items.length
  const pageCount = Math.max(1, Math.ceil(total / pageSize))
  const current = Math.min(Math.max(1, page), pageCount)
  const start = (current - 1) * pageSize
  const slice = items.slice(start, start + pageSize)
  return {
    items: slice,
    page: current,
    pageCount,
    total,
    from: total ? start + 1 : 0,
    to: start + slice.length,
  }
}
