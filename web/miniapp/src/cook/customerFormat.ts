import type { CookCustomerRow } from '../api/types.ts'
import { currentLanguage, t } from '../i18n/index.ts'
import { addDays, tashkentToday } from '../format.ts'

const months = {
  uz: ['yan', 'fev', 'mar', 'apr', 'may', 'iyn', 'iyl', 'avg', 'sen', 'okt', 'noy', 'dek'],
  ru: ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'],
  en: ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'],
}

/** "2026-12-08" → "8-dek" (uz), "8 дек" (ru), "Dec 8" (en); today and yesterday in words unless `words` is false. */
export function shortDate(iso: string, { words = true }: { words?: boolean } = {}): string {
  const today = tashkentToday()
  if (words && iso === today) return t('dateToday')
  if (words && iso === addDays(today, -1)) return t('dateYesterday')
  const [, m, d] = iso.split('-')
  const lang = currentLanguage()
  const month = months[lang][Number(m) - 1]
  const day = String(Number(d))
  return lang === 'uz' ? `${day}-${month}` : lang === 'ru' ? `${day} ${month}` : `${month} ${day}`
}

/**
 * Whether a customer has paid, by one rule for the list, its filter and the card. An order is charged when its menu closes:
 * while one waits for that, nothing unpaid does not mean paid.
 */
export function paidState({ debt, orderCount, waitingOrders }: Pick<CookCustomerRow, 'debt' | 'orderCount' | 'waitingOrders'>): 'unpaid' | 'none' | 'waiting' | 'paid' {
  if (debt > 0) return 'unpaid'
  if (orderCount === 0) return 'none'
  return waitingOrders ? 'waiting' : 'paid'
}

/** "Dilnoza Karimova" → "DK"; "Nodira opa" → "NO"; one word → one letter. */
export function initials(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean)
  return words.slice(0, 2).map((word) => Array.from(word)[0]?.toUpperCase() ?? '').join('')
}
