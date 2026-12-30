import { useSyncExternalStore } from 'react'
import type { MouseEvent } from 'react'
import type * as Api from '../api/contract.generated.ts'

export type StoreRoute = { name: 'home' } | { name: 'dish'; id: number } | { name: 'cart' } | { name: 'missing' }

export function readRoute(path: string): StoreRoute {
  if (path === '/') return { name: 'home' }
  if (path === '/savat') return { name: 'cart' }
  const id = /^\/t\/(\d+)$/.exec(path)?.[1]
  return id ? { name: 'dish', id: Number(id) } : { name: 'missing' }
}

export const dishPath = (id: number) => `/t/${id}`

const DAY = 'day'

/** The day in the address (`?day=2026-12-30`), so a day can be sent to somebody and stays after a dish was looked at. */
export function askedDay(days: Api.StoreDay[]): Api.StoreDay | undefined {
  const asked = new URLSearchParams(window.location.search).get(DAY)
  return days.find((day) => day.date === asked)
}

export const dayPath = (day: Api.StoreDay) => `/?${DAY}=${day.date}`
export const cartPath = (day: Api.StoreDay) => `/savat?${DAY}=${day.date}`

const listeners = new Set<() => void>()

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  window.addEventListener('popstate', listener)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('popstate', listener)
  }
}

export function usePath(): string {
  return useSyncExternalStore(subscribe, () => window.location.pathname)
}

function keptState(): { y?: unknown; day?: unknown } {
  const state: unknown = window.history.state
  return typeof state === 'object' && state !== null ? state : {}
}

/** The day whose menu the visitor came from. */
export const keptDay = (days: Api.StoreDay[]) => days.find((day) => day.date === keptState().day)

/** Where the page was scrolled to when the visitor left it: back from a dish comes to the same place of the menu. */
export function keptScroll(): number {
  const { y } = keptState()
  return typeof y === 'number' ? y : 0
}

/** A link of the site opens without loading the page again; with a modifier key it is the browser's own link. */
export function follow(event: MouseEvent<HTMLAnchorElement>): void {
  if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
  event.preventDefault()
  const day = new URLSearchParams(window.location.search).get(DAY)
  window.history.replaceState({ ...keptState(), y: window.scrollY }, '')
  window.history.pushState({ y: 0, day }, '', event.currentTarget.href)
  listeners.forEach((listener) => listener())
}
