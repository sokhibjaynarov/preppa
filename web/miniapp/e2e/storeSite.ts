import type { Page, Route } from '@playwright/test'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import type * as Api from '../src/api/contract.generated.ts'

// A cook's public site (src/store) out of `dist-store`, with the page the API writes around it and mocked answers.

export const SITE = 'https://aziza.preppa.test'
const dist = join(import.meta.dirname, '../dist-store')

const instant = (day: string, time: string) => `${day}T${time}:00+05:00`

export const store: Api.StoreResponse = {
  name: 'Aziza oshxonasi',
  photoUrl: null,
  about: 'Uyda pishirilgan issiq tushlik, har kuni ertalabki masalliqdan.',
  district: 'Chilonzor',
  instagramUrl: 'https://www.instagram.com/aziza.osh/',
  accent: 'berry',
  botUsername: 'aziza_osh_bot',
  delivery: { mode: 'fixed', fixedFee: 8000, baseFee: 0, perKmFee: 0, maxRadiusKm: null, freeFromSubtotal: 150000, freeFromPortions: null, freeWithinKm: null, pickup: true },
  today: '2026-12-29',
  days: [
    { id: 1, date: '2026-12-29', status: 'open', deadlineAt: instant('2026-12-29', '10:30'), acceptingOrders: true, orderUrl: 'https://t.me/aziza_osh_bot?startapp=m_1' },
    { id: 2, date: '2026-12-30', status: 'open', deadlineAt: instant('2026-12-29', '21:00'), acceptingOrders: true, orderUrl: 'https://t.me/aziza_osh_bot?startapp=m_2' },
    { id: 3, date: '2026-12-31', status: 'open', deadlineAt: instant('2026-12-30', '21:00'), acceptingOrders: true, orderUrl: 'https://t.me/aziza_osh_bot?startapp=m_3' },
  ],
}

const row = (id: number, name: string, category: Api.DishCategory, price: number, more: Partial<Api.StoreMenuItem> = {}): Api.StoreMenuItem => ({
  id, kind: 'dish', dishId: id, setId: null, name, description: null, category, photoUrl: null, price, remaining: null, soldOut: false,
  soldOutReason: null, components: null, separateSum: null, saving: null, bonuses: [], ...more,
})
const part = (dishId: number, name: string, category: Api.DishCategory, qty = 1): Api.StoreSetComponent => ({ dishId, name, category, qty, photoUrl: null })

export const items: Api.StoreMenuItem[] = [
  row(50, 'Tushlik seti', null as never, 45000, {
    kind: 'set', dishId: null, setId: 5, category: null, remaining: 6, separateSum: 53000, saving: 8000,
    components: [part(11, 'Mastava', 'first_course'), part(12, 'Toshkent oshi', 'second_course'), part(14, 'Non', 'other', 2)],
  }),
  row(11, 'Mastava', 'first_course', 22000, { description: "Guruch va mol go'shtli sho'rva, qatiq bilan" }),
  row(12, 'Toshkent oshi', 'second_course', 35000, { description: "Devzira guruchi, mol go'shti, bedana tuxumi", remaining: 4 }),
  row(13, 'Qovurma lagʻmon', 'second_course', 32000, { soldOut: true, remaining: 0 }),
  row(15, 'Achichuk', 'salad', 12000),
]

export const dishes: Api.StoreDish[] = [
  ...items.filter((item) => item.kind === 'dish').map((item) => ({ id: item.id, name: item.name, description: item.description, category: item.category!, photoUrl: item.photoUrl, price: item.price })),
  { id: 16, name: 'Manti', description: "Qo'lda tugilgan, bug'da pishgan", category: 'second_course', photoUrl: null, price: 30000 },
]

export const menuOf = (day: Api.StoreDay, rows = items): Api.StoreMenuResponse => ({
  id: day.id, date: day.date, deadlineAt: day.deadlineAt, deliveryFrom: instant(day.date, '12:00'), deliveryTo: instant(day.date, '13:30'),
  status: day.status, acceptingOrders: day.acceptingOrders, sellMode: 'mixed', items: rows,
})

export type Site = {
  store: Api.StoreResponse
  items: Api.StoreMenuItem[]
  dishes: Api.StoreDish[]
  photos?: Record<string, string>
  /** What the visitor's browser sent. */
  carts: Api.StoreCartRequest[]
  events: Api.StoreEventKind[]
}

export const site = (change: Partial<Api.StoreResponse> = {}, more: Partial<Site> = {}): Site => ({ store: { ...store, ...change }, items, dishes, carts: [], events: [], ...more })

/** The page of src/Api/Store/StorePage.cs; StorePageTests holds it to the same names. */
const html = (shown: Site) => `<!doctype html>
<html lang="uz" data-accent="${shown.store.accent}"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<link rel="stylesheet" href="/store.css"><script type="module" src="/store.js"></script></head>
<body><div id="root"><header class="store-head"><h1 class="store-name"></h1><p></p></header></div></body></html>`

/** Answers everything the site asks for; an address nobody expects fails the test through a page error. */
export async function serveSite(page: Page, shown: Site = site()): Promise<void> {
  const json = (route: Route, body: unknown) => route.fulfill({ json: body })
  await page.route(`${SITE}/**`, (route) => {
    const { pathname } = new URL(route.request().url())
    const menu = /^\/api\/store\/menus\/(\d+)$/.exec(pathname)
    if (pathname === '/api/store') return json(route, shown.store)
    if (pathname === '/api/store/dishes') return json(route, shown.dishes)
    if (pathname === '/api/store/carts') {
      const cart = route.request().postDataJSON() as Api.StoreCartRequest
      shown.carts.push(cart)
      return json(route, { telegramUrl: `https://t.me/aziza_osh_bot?startapp=w_${cart.clientRequestId.slice(0, 22)}` } satisfies Api.StoreCartResponse)
    }
    if (pathname === '/api/store/events') {
      shown.events.push((route.request().postDataJSON() as Api.StoreEventRequest).kind)
      return route.fulfill({ status: 204 })
    }
    if (menu) {
      const day = shown.store.days.find((candidate) => candidate.id === Number(menu[1]))
      return day ? json(route, menuOf(day, shown.items)) : route.fulfill({ status: 404, json: {} })
    }
    if (pathname === '/store.js') return route.fulfill({ contentType: 'text/javascript', body: readFileSync(join(dist, 'store.js')) })
    if (pathname === '/store.css') return route.fulfill({ contentType: 'text/css', body: readFileSync(join(dist, 'store.css')) })
    const photo = shown.photos?.[pathname]
    if (photo) return route.fulfill({ path: photo })
    if (pathname.startsWith('/api/')) return route.fulfill({ status: 404, json: {} })
    return route.fulfill({ contentType: 'text/html; charset=utf-8', body: html(shown) })
  })
}
