import type { AttentionItem } from '../../api/types.ts'
import { formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

/** The reason a row is on "E’tibor talab qiladi", as one readable sentence. */
export function attentionText(item: AttentionItem): string {
  switch (item.kind) {
    case 'no_menu':
      return t('attention.no_menu', { days: item.days ?? 0 })
    case 'trial_ending':
      return (item.days ?? 0) <= 0
        ? t('attention.trial_ending_today')
        : t('attention.trial_ending', { days: item.days ?? 0 })
    case 'payment_overdue':
      return t('attention.payment_overdue', { amount: formatMoney(item.amount ?? 0) })
    case 'bot_removed':
      return t('attention.bot_removed', { group: item.group ?? '—' })
    case 'errors':
      return t('attention.errors', { count: item.count ?? 0 })
  }
}
