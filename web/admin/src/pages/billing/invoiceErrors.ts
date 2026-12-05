import { ApiError } from '../../api/client.ts'
import { t } from '../../i18n/index.ts'

/** The message of a failed invoice action (409: already paid or cancelled, or today's reminder already went). */
export function invoiceErrorText(error: unknown, action: 'paid' | 'cancel' | 'remind'): string {
  if (error instanceof ApiError) {
    if (error.status === 403) return t('common.forbidden')
    if (error.status === 404) return t('invoice.error.notFound')
    if (error.status === 409) return t(action === 'remind' ? 'invoice.error.remindConflict' : 'invoice.error.conflict')
    if (error.status === 400) return t('invoice.error.invalid')
  }
  return t('invoice.error.failed')
}
