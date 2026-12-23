import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useRef } from 'react'
import { readOnlyRefusal, useReadOnly } from '../cook/impersonation.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'
import { haptic } from '../telegram/sdk.ts'
import { useToast } from '../ui/useToast.ts'
import { ApiError, NetworkError } from './client.ts'

/**
 * A mutation that refreshes the given cached queries when it succeeds, and when its answer never came: the server may
 * have done it. `mutate` is ignored while this save is in flight: a double tap (two taps before React re-renders the
 * button as busy, or Telegram's MainButton) must not send the same change twice. An admin's read-only session ("Oshpaz
 * nomidan kirish") sends nothing: the save fails at once with the server's own refusal (`impersonation_read_only`), which
 * the screen shows like any other.
 * `options.done`: the toast that confirms the save ("Taom saqlandi"). A form that stays on screen after its save, or
 * leaves it, must say that it worked: without it the cook sees nothing change. The phone also taps (success or failure).
 * `options.staleOn`: the refusals (`code`) that mean the screen showed something old. The same queries are refreshed
 * before the error shows, so the words and the numbers next to them match. `options.failed`: what the form changes for
 * the next try (a new request id, an emptied field, the order loaded again), once per failed save, with the input it was
 * about; the button stays busy until it is done.
 */
export function useSave<TInput, TResult>(
  send: (input: TInput) => Promise<TResult>,
  invalidate: readonly (readonly unknown[])[],
  onSuccess?: (result: TResult, input: TInput) => void,
  options: {
    done?: MessageKey | ((result: TResult) => MessageKey)
    staleOn?: readonly string[]
    failed?: (error: Error, input: TInput) => void | Promise<void>
  } = {},
) {
  const client = useQueryClient()
  const readOnly = useReadOnly()
  const toast = useToast()
  const inFlight = useRef(false)
  const refresh = () => Promise.all(invalidate.map((queryKey) => client.invalidateQueries({ queryKey })))
  const mutation = useMutation({
    mutationFn: (input: TInput) => (readOnly ? Promise.reject(readOnlyRefusal()) : send(input)),
    onSuccess: async (result, input) => {
      await refresh()
      onSuccess?.(result, input)
      haptic('success')
      if (options.done) toast(t(typeof options.done === 'function' ? options.done(result) : options.done))
    },
    onError: async (error, input) => {
      haptic('error')
      // Not waited for: without a connection these reads take long, and the next try must not wait for them.
      if (error instanceof NetworkError) void refresh()
      if (error instanceof ApiError && error.code !== null && options.staleOn?.includes(error.code)) await refresh()
      await options.failed?.(error, input)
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
