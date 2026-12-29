import { useSyncExternalStore } from 'react'
import type { MouseEvent } from 'react'

export type StoreRoute = { name: 'home' } | { name: 'dish'; id: number } | { name: 'missing' }

export function readRoute(path: string): StoreRoute {
  if (path === '/') return { name: 'home' }
  const id = /^\/t\/(\d+)$/.exec(path)?.[1]
  return id ? { name: 'dish', id: Number(id) } : { name: 'missing' }
}

export const dishPath = (id: number) => `/t/${id}`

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

/** Where the page was scrolled to when the visitor left it: back from a dish comes to the same place of the menu. */
export function keptScroll(): number {
  const state: unknown = window.history.state
  return typeof state === 'object' && state !== null && 'y' in state && typeof state.y === 'number' ? state.y : 0
}

/** A link of the site opens without loading the page again; with a modifier key it is the browser's own link. */
export function follow(event: MouseEvent<HTMLAnchorElement>): void {
  if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
  event.preventDefault()
  window.history.replaceState({ y: window.scrollY }, '')
  window.history.pushState({ y: 0 }, '', event.currentTarget.href)
  listeners.forEach((listener) => listener())
}
