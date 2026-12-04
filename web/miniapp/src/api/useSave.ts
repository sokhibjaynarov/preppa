import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useRef } from 'react'

/**
 * A mutation that refreshes the given cached queries when it succeeds. `mutate` is ignored while this save is in
 * flight: a double tap (two taps before React re-renders the button as busy, or Telegram's MainButton) must not
 * send the same change twice.
 */
export function useSave<TInput, TResult>(
  send: (input: TInput) => Promise<TResult>,
  invalidate: readonly (readonly unknown[])[],
  onSuccess?: (result: TResult, input: TInput) => void,
) {
  const client = useQueryClient()
  const inFlight = useRef(false)
  const mutation = useMutation({
    mutationFn: send,
    onSuccess: async (result, input) => {
      await Promise.all(invalidate.map((queryKey) => client.invalidateQueries({ queryKey })))
      onSuccess?.(result, input)
    },
  })

  const mutate = (input: TInput) => {
    if (inFlight.current) return
    inFlight.current = true
    mutation.mutate(input, {
      onSettled: () => {
        inFlight.current = false
      },
    })
  }

  return { ...mutation, mutate }
}
