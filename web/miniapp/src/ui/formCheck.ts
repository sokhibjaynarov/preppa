import { useEffect, useRef, useState } from 'react'
import type { RefObject } from 'react'
import { ApiError } from '../api/client.ts'

/** What is wrong, by field; null or absent: nothing. */
export type Problems = Record<string, string | null | undefined>

/**
 * The one way a form is saved, by its own submit button and by Telegram's MainButton alike (which skips the browser's
 * `required`): check, show each problem under its field, move the focus to the first one, send only when there is none.
 * A field marks itself with `aria-invalid` (`Field`'s `error`); a problem that belongs to no single input is a
 * `FieldProblem`. `form` goes on the element that holds them. `refusal` is the save's error: a field the server refused
 * (`fieldRefusal`) takes the focus the same way.
 */
export function useFormCheck<T extends HTMLElement = HTMLFormElement>(problems: Problems, refusal?: unknown) {
  const form: RefObject<T | null> = useRef<T>(null)
  const [attempt, setAttempt] = useState(0)

  // After the render that shows the problems.
  useEffect(() => {
    if (attempt > 0) focusFirstProblem(form.current)
  }, [attempt])

  useEffect(() => {
    if (refusal instanceof ApiError && refusal.status === 400) focusFirstProblem(form.current)
  }, [refusal])

  return {
    form,
    /** A field's problem, shown once the user has tried to save. */
    problem: (field: string): string | undefined => (attempt > 0 ? (problems[field] ?? undefined) : undefined),
    checked: (send: () => void) => () => {
      if (Object.values(problems).some(Boolean)) setAttempt((current) => current + 1)
      else send()
    },
  }
}

function focusFirstProblem(within: HTMLElement | null): void {
  const first = within?.querySelector<HTMLElement>('[aria-invalid="true"], [data-problem]')
  if (!first) return
  first.focus({ preventScroll: true })
  first.scrollIntoView?.({ block: 'center' })
}
