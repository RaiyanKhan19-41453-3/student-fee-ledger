import { useState } from 'react'
import { paginate } from '../lib/pagination'

export function usePaged<T>(items: T[], pageSize: number) {
  const [page, setPage] = useState(1)
  return { ...paginate(items, page, pageSize), setPage }
}
