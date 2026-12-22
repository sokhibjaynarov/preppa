import { Alert } from '../ui/ui.tsx'
import { customerErrorText } from './text.ts'

/** A failed call in the customer's words, with an optional retry. */
export function CustomerError({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null
  return <Alert text={customerErrorText(error)} onRetry={onRetry} />
}

/** A read that failed with nothing on the screen yet. With data the screen stays, and `StaleNote` says it is not fresh. */
export function LoadError({ query }: { query: { data: unknown; error: unknown; refetch: () => unknown } }) {
  if (query.data !== undefined) return null
  return <CustomerError error={query.error} onRetry={() => void query.refetch()} />
}
