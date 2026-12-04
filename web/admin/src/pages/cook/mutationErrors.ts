import { ApiError } from '../../api/client.ts'
import { t } from '../../i18n/index.ts'

/** Field → message of a 400 ValidationProblem (ASP.NET keys: camelCase field names). */
export function fieldErrors(error: unknown): Record<string, string> {
  if (!(error instanceof ApiError) || error.status !== 400) return {}
  const messages: Record<string, string> = {}
  for (const [field, list] of Object.entries(error.fieldErrors)) {
    const key = field.charAt(0).toLowerCase() + field.slice(1)
    if (list.length > 0) messages[key] = list.join(' ')
  }
  return messages
}

/** The form-level message for a failed mutation. */
export function mutationErrorTitle(error: unknown, invalid: string, failed: string): string {
  if (error instanceof ApiError && error.status === 403) return t('common.forbidden')
  if (error instanceof ApiError && error.status === 400) return invalid
  return failed
}

export function errorStatus(message: string | undefined) {
  return message === undefined ? undefined : ({ type: 'error', message } as const)
}
