import { useMutation, type UseMutationOptions } from '@tanstack/react-query'
import { useRef } from 'react'

/**
 * useMutation plus a synchronous ref lock: a fast double click cannot start a
 * second request (React state updates are asynchronous).
 */
export function useGuardedMutation<TData = unknown, TVariables = void>(
  options: UseMutationOptions<TData, Error, TVariables>
) {
  const lock = useRef(false)
  const mutation = useMutation<TData, Error, TVariables>({
    ...options,
    onSettled: (...args) => {
      lock.current = false
      options.onSettled?.(...args)
    },
  })

  const mutateGuarded = (variables: TVariables): void => {
    if (lock.current) return
    lock.current = true
    mutation.mutate(variables)
  }

  return { ...mutation, mutateGuarded }
}
