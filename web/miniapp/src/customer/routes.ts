import { createContext, useContext } from 'react'
import type { ApiClient } from '../api/client.ts'
import type { Language } from '../i18n/index.ts'
import type { CustomerMe } from '../api/customerTypes.ts'
import type { Cart, CartStore } from './cart.ts'
import type { CustomerLaunch } from './launch.ts'

/** What the menu screen says about a cart from the site that could not be taken over as it was. `day`: its menu's date. */
export type WebCartNote = { problem: 'partial' | 'nothing' | 'gone' } | { problem: 'closed'; day: string }

/** Screens of the customer app. Tabs are the roots; the rest is pushed on top. */
export type CustomerRoute =
  /** Without `menuId`: the standard day (see `MenuScreen`). `notRepeated`: what "Takrorlash" could not put in the cart. */
  | { name: 'menu'; menuId?: number | null; editOrderId?: number; notice?: 'already_ordered'; notRepeated?: string; webCart?: WebCartNote }
  /** Takes over the cart filled on the cook's site, then goes on to the menu or the cart. */
  | { name: 'web-cart'; token: string }
  | { name: 'onboarding'; menuId: number }
  | { name: 'cart'; menuId: number }
  /** "Barcha taomlar": the cook's catalog, read-only. */
  | { name: 'dishes' }
  /** One set of a menu (step 17): its composition and saving. */
  | { name: 'set'; menuId: number; id: number }
  | { name: 'order'; id: number; notice?: 'placed' }
  | { name: 'orders' }
  /** `typed`: the name field when the language was changed, which draws every screen anew, and the saved name it was typed over. */
  | { name: 'profile'; typed?: { name: string; over: string } }
  /** A personal address: new, or `id` to edit; `menuId`: from that menu's cart, which then orders to it. */
  | { name: 'address-form'; id?: number; menuId?: number }

export type CustomerTab = 'menu' | 'orders' | 'profile'

export const customerTabs: CustomerTab[] = ['menu', 'orders', 'profile']

export function customerTabOf(route: CustomerRoute): CustomerTab {
  switch (route.name) {
    case 'orders':
    case 'order':
      return 'orders'
    case 'profile':
    case 'address-form':
      return 'profile'
    default:
      return 'menu'
  }
}

/** After the menu: the cart, or first what an order cannot be placed without. */
export function orderStep(menuId: number, me: CustomerMe | undefined, cart: Cart): CustomerRoute {
  const profile = me?.profile
  // Step 19: a customer without an address who picks up (the cook offers pickup) goes straight to the cart.
  const pickupOnly = profile && !profile.address && me.cook.delivery?.pickup && cart.pickup === true
  return profile?.address || pickupOnly ? { name: 'cart', menuId } : { name: 'onboarding', menuId }
}

export type CustomerNavigation = {
  route: CustomerRoute
  push: (route: CustomerRoute) => void
  replace: (route: CustomerRoute) => void
  back: () => void
  tab: (tab: CustomerTab) => void
}

/** Session-wide facts every screen needs. */
export type CustomerSession = {
  api: ApiClient
  launch: CustomerLaunch
  botId: number | null
  /** The cook's read-only "customer view": no ordering, no onboarding, no profile. */
  preview: boolean
  carts: CartStore
  /** Switches the display language at once (the profile saves it on the server). */
  changeLanguage: (language: Language) => void
  /** Their data is erased: the whole app ends, and nothing asks the server any more. */
  onForgotten?: () => void
}

export const CustomerNavigationContext = createContext<CustomerNavigation | null>(null)
export const CustomerSessionContext = createContext<CustomerSession | null>(null)

export function useCustomerNavigation(): CustomerNavigation {
  const navigation = useContext(CustomerNavigationContext)
  if (!navigation) throw new Error('useCustomerNavigation must be used inside <CustomerApp>')
  return navigation
}

export function useCustomerSession(): CustomerSession {
  const session = useContext(CustomerSessionContext)
  if (!session) throw new Error('useCustomerSession must be used inside <CustomerApp>')
  return session
}
