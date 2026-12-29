import type * as Api from '../api/contract.generated.ts'
import type { CustomerMenu } from '../api/customerTypes.ts'
import { formatPeriod } from '../format.ts'
import { t } from '../i18n/index.ts'
import { emptyCart, maxQty } from './cart.ts'
import type { Cart } from './cart.ts'
import type { WebCartNote } from './routes.ts'

/** The site's cart as far as the menu still has it: a sold-out or removed row is left out, one that ran low is cut. */
export function cartFromSite(token: string, lines: Api.WebCartLine[], menu: CustomerMenu): { cart: Cart; problem: 'partial' | 'nothing' | null } {
  const kept: Record<string, number> = {}
  let whole = true
  for (const line of lines) {
    const item = menu.items.find((candidate) => candidate.id === line.menuItemId)
    const qty = item ? Math.min(line.qty, maxQty(emptyCart, item)) : 0
    if (qty > 0) kept[String(line.menuItemId)] = qty
    if (qty < line.qty) whole = false
  }
  return { cart: { ...emptyCart, lines: kept, webCart: token }, problem: whole ? null : Object.keys(kept).length > 0 ? 'partial' : 'nothing' }
}

export function webCartNotice(note: WebCartNote): string {
  switch (note.problem) {
    case 'partial':
      return t('custWebCartPartial')
    case 'nothing':
      return t('custWebCartNothing')
    case 'gone':
      return t('custWebCartGone')
    case 'closed':
      return t('custWebCartClosed', { date: formatPeriod('day', note.day, note.day) })
  }
}
