import type * as Api from '../api/contract.generated.ts'
import { linesOf, useCart } from './cart.ts'
import { OrderBar } from './parts.tsx'
import { useMenu } from './queries.ts'
import { cartPath, follow } from './routes.ts'
import { s } from './texts.ts'
import { sum } from './words.ts'

/** The button of an open day: its cart, or with nothing in it the bot itself, for whoever orders there anyway. */
export function DayBar({ day }: { day: Api.StoreDay }) {
  const menu = useMenu(day.id)
  const { count, subtotal } = linesOf(useCart(day.id), menu.data)
  if (!day.acceptingOrders || !day.orderUrl) return null
  return count > 0 ? <OrderBar url={cartPath(day)} label={s('cart', { count: String(count), sum: sum(subtotal) })} onClick={follow} /> : <OrderBar url={day.orderUrl} label={s('order')} />
}
