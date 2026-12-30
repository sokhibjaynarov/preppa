import { createContext, useContext } from 'react'
import type { ApiClient } from '../api/client.ts'

/** Screens of the cook panel. Tabs are the roots; everything else is pushed on top of a tab. */
export type CookRoute =
  | { name: 'today' }
  | { name: 'menus' }
  | { name: 'menu'; id: number; groupIds?: number[] }
  | { name: 'menu-new' }
  | { name: 'menu-edit'; id: number }
  | { name: 'orders'; menuId?: number }
  | { name: 'summary'; menuId: number }
  | { name: 'courier'; menuId: number }
  | { name: 'order-new'; menuId: number }
  | { name: 'order-edit'; menuId: number; orderId: number; notice?: 'already_ordered' }
  | { name: 'order-receipt'; menuId: number; orderId: number }
  | { name: 'dishes' }
  | { name: 'dish'; id?: number }
  | { name: 'set'; id?: number }
  | { name: 'bonus'; id?: number }
  | { name: 'more' }
  | { name: 'addresses' }
  | { name: 'address'; id?: number }
  | { name: 'groups' }
  | { name: 'group'; id: number }
  | { name: 'settings' }
  | { name: 'delivery' }
  | { name: 'site' }
  | { name: 'customers' }
  | { name: 'customer'; id: number }
  | { name: 'reports' }

/**
 * Screens that are one form with its own save button (the native MainButton, or a bar fixed at the bottom outside
 * Telegram). They have no tab bar: the bar and the save button would stack at the bottom of the screen.
 */
const formScreens: ReadonlySet<CookRoute['name']> = new Set(['menu-new', 'menu-edit', 'dish', 'set', 'bonus', 'address', 'group', 'settings', 'delivery', 'site', 'order-new', 'order-edit', 'order-receipt'])

export function isFormRoute(route: CookRoute): boolean {
  return formScreens.has(route.name)
}

export type Tab = 'today' | 'menus' | 'orders' | 'dishes' | 'more'

export const tabs: Tab[] = ['today', 'menus', 'orders', 'dishes', 'more']

/** The tab a screen belongs to (highlighted in the tab bar). */
export function tabOf(route: CookRoute): Tab {
  switch (route.name) {
    case 'today':
      return 'today'
    case 'menus':
    case 'menu':
    case 'menu-new':
    case 'menu-edit':
      return 'menus'
    case 'orders':
    case 'order-new':
    case 'order-edit':
    case 'order-receipt':
    case 'summary':
    case 'courier':
      return 'orders'
    case 'dishes':
    case 'dish':
    case 'set':
    case 'bonus':
      return 'dishes'
    default:
      return 'more'
  }
}

export type Navigation = {
  route: CookRoute
  /** Opens a screen on top of the current one (Telegram's back button returns). */
  push: (route: CookRoute) => void
  /** Replaces the current screen (e.g. a saved form becomes the saved item). */
  replace: (route: CookRoute) => void
  back: () => void
  /** Switches to a tab, dropping the stack. */
  tab: (tab: Tab) => void
}

export const NavigationContext = createContext<Navigation | null>(null)

export function useNavigation(): Navigation {
  const navigation = useContext(NavigationContext)
  if (!navigation) throw new Error('useNavigation must be used inside <CookApp>')
  return navigation
}

export const ApiContext = createContext<ApiClient | null>(null)

export function useApi(): ApiClient {
  const api = useContext(ApiContext)
  if (!api) throw new Error('useApi must be used inside <CookApp>')
  return api
}

/** Opens the read-only customer view of the cook's own Mini App ("Mijoz ko'rinishi"); null when not offered. */
export const CustomerPreviewContext = createContext<(() => void) | null>(null)
