import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import type { ApiClient } from '../../api/client.ts'
import type * as Api from '../../api/contract.generated.ts'
import type { CustomerMe, CustomerMenu, CustomerMenuDays } from '../../api/customerTypes.ts'
import { t } from '../../i18n/index.ts'
import { isGone } from '../../ui/helpers.ts'
import { Loading, Screen } from '../../ui/ui.tsx'
import type { Cart } from '../cart.ts'
import { markWebCartTaken } from '../launch.ts'
import { customerKeys } from '../queries.ts'
import { orderStep, useCustomerNavigation, useCustomerSession } from '../routes.ts'
import type { CustomerRoute } from '../routes.ts'
import { LoadError } from '../ui.tsx'
import { cartFromSite } from '../webCart.ts'

/** `cart`: what goes into the menu's cart. `then`: opened over the menu when nothing has to be said there. */
type Taken = { menuId: number | null; menu: CustomerRoute; cart?: Cart; then?: CustomerRoute }

/** Null: there is no such cart or menu (any more). */
async function found<T>(read: Promise<T>): Promise<T | null> {
  try {
    return await read
  } catch (error) {
    if (isGone(error)) return null
    throw error
  }
}

async function takeOver(token: string, api: ApiClient, client: ReturnType<typeof useQueryClient>): Promise<Taken> {
  const site = await found(api.get<Api.CustomerWebCartResponse>(`/api/customer/web-carts/${token}`))
  if (!site) return { menuId: null, menu: { name: 'menu', menuId: null, webCart: { problem: 'gone' } } }

  const { menuId } = site
  const read = <T,>(queryKey: readonly unknown[], path: string) => client.fetchQuery({ queryKey, queryFn: () => api.get<T>(path), staleTime: 0 })
  const [menu, me] = await Promise.all([
    found(read<CustomerMenu>(customerKeys.menu(menuId), `/api/customer/menus/${menuId}`)),
    read<CustomerMe>(customerKeys.me, '/api/customer/me'),
  ])
  // Taken back by the cook: the menu screen says so and shows the way on.
  if (!menu) return { menuId, menu: { name: 'menu', menuId } }

  // One order per menu: it stays as it is, and opens to be changed.
  if (menu.myOrderId !== null) return { menuId, menu: { name: 'menu', menuId, editOrderId: menu.myOrderId, notice: 'already_ordered' } }

  if (!menu.acceptingOrders) {
    const { menus } = await read<CustomerMenuDays>(customerKeys.menuDays, '/api/customer/menus/available')
    const open = menus.find((day) => day.acceptingOrders)
    // Without an open day its own menu says that it is closed.
    return { menuId, menu: open ? { name: 'menu', menuId: open.id, webCart: { problem: 'closed', day: menu.date } } : { name: 'menu', menuId } }
  }

  const { cart, problem } = cartFromSite(token, site.lines, menu)
  return problem
    ? { menuId, cart, menu: { name: 'menu', menuId, webCart: { problem } } }
    : { menuId, cart, menu: { name: 'menu', menuId }, then: orderStep(menuId, me, cart) }
}

/**
 * The customer filled a cart on the cook's site and came to finish it (21-qadam). The menu decides what of it there still
 * is, and at what price. It takes the place of a cart of that menu that was not sent, once a session (`markWebCartTaken`).
 */
export function WebCartScreen({ token }: { token: string }) {
  const { api, botId, carts } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const taken = useQuery({ queryKey: ['customer', 'web-cart', token], queryFn: () => takeOver(token, api, client) })

  const done = useRef(false)
  useEffect(() => {
    if (!taken.data || done.current) return
    done.current = true
    const { menuId, menu, cart, then } = taken.data
    if (menuId !== null) {
      if (cart) carts.set(menuId, cart)
      markWebCartTaken(botId, token, menuId)
    }
    navigation.replace(menu)
    if (then) navigation.push(then)
  }, [taken.data, carts, botId, token, navigation])

  return (
    <Screen title={t('custCartTitle')}>
      {taken.error ? <LoadError query={taken} /> : <Loading />}
    </Screen>
  )
}
