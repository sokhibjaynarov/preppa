import { ApiError, NetworkError } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'
import { errorText } from '../ui/helpers.ts'

/** Customer wording where the shared (cook-facing) code text would read wrong. */
const customerCodes: Partial<Record<string, MessageKey>> = {
  already_ordered: 'custCode_already_ordered',
  unknown_address: 'code_address_required',
  delivery_point_required: 'custNeedsPoint',
}

export function customerErrorText(error: unknown): string {
  if (error instanceof NetworkError) return t('network')
  if (error instanceof ApiError) {
    if (error.status === 429) return t('tooManyRequests')
    const key = error.code ? customerCodes[error.code] : undefined
    if (key) return t(key)
  }

  return errorText(error)
}
