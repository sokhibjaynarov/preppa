import { t } from '../i18n/index.ts'
import { Button } from '../ui/ui.tsx'
import { customerErrorText } from './text.ts'

/** A failed call in the customer's words, with an optional retry. */
export function CustomerError({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null
  return (
    <div role="alert" className="error">
      <span>{customerErrorText(error)}</span>
      {onRetry && <Button variant="link" onClick={onRetry}>{t('retryLoad')}</Button>}
    </div>
  )
}
