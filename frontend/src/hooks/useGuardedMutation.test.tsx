// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, renderHook, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { useGuardedMutation } from './useGuardedMutation'

describe('useGuardedMutation double-click guard', () => {
  it('a fast second call is dropped, and the lock releases after settle', async () => {
    const qc = new QueryClient({ defaultOptions: { mutations: { retry: false } } })
    const wrapper = ({ children }: { children: React.ReactNode }) => (
      <QueryClientProvider client={qc}>{children}</QueryClientProvider>
    )
    const mutationFn = vi.fn(async (v: number) => v * 2)
    const { result } = renderHook(() => useGuardedMutation({ mutationFn }), { wrapper })

    // Two synchronous calls (the double-click): only the first may run.
    // (TanStack starts the mutation asynchronously, so wait for the call,
    // then assert the second call never produced another one.)
    act(() => {
      result.current.mutateGuarded(21)
      result.current.mutateGuarded(21)
    })
    await waitFor(() => expect(mutationFn).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(result.current.isSuccess).toBe(true))
    expect(mutationFn).toHaveBeenCalledTimes(1)
    expect(result.current.data).toBe(42)

    // After settle the guard releases: a new logical attempt runs normally.
    act(() => result.current.mutateGuarded(10))
    await waitFor(() => expect(result.current.data).toBe(20))
    expect(mutationFn).toHaveBeenCalledTimes(2)
  })
})
