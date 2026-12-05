import { Alert } from '../ui/ui.tsx'
import { customerErrorText } from './text.ts'

/** A failed call in the customer's words, with an optional retry. */
export function CustomerError({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null
  return <Alert text={customerErrorText(error)} onRetry={onRetry} />
}
