import { refusedWith } from '../api/client.ts'
import { money } from '../format.ts'
import { t } from '../i18n/index.ts'

/**
 * A confirm refused with `amount_changed`, in words: the amount the cook saw and the one there is now ("Summa o'zgardi:
 * 35 000 → 95 000 so'm"). Null: another failure, or there is nothing left to confirm.
 */
export function amountChangedText(error: unknown, seen: number): string | null {
  if (!refusedWith(error, 'amount_changed')) return null
  const now = error.body.amount
  return typeof now === 'number' ? t('amountChanged', { old: money(seen), new: t('sum', { sum: money(now) }) }) : null
}
