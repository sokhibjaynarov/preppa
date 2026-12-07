import type { Dish, Menu, StartChecklist, Today } from '../api/types.ts'

export const plov: Dish = {
  id: 1,
  name: 'Plov',
  description: 'Guruch, sabzi',
  category: 'second_course',
  price: 30000,
  defaultLimit: 20,
  archived: false,
  photoUrl: null,
}

export const salad: Dish = { ...plov, id: 2, name: 'Salat', category: 'salad', price: 12000, defaultLimit: null }

export function menu(overrides: Partial<Menu> = {}): Menu {
  return {
    id: 5,
    date: '2026-12-05',
    deadlineAt: '2026-12-05T06:00:00Z',
    deliveryFrom: '2026-12-05T07:30:00Z',
    deliveryTo: '2026-12-05T08:30:00Z',
    status: 'draft',
    publishAt: null,
    items: [
      { id: 11, dishId: 1, name: 'Plov', category: 'second_course', photoUrl: null, price: 30000, portionLimit: 5, soldCount: 2, soldOut: false },
    ],
    posts: [],
    ...overrides,
  }
}

export const doneChecklist: StartChecklist = {
  botReady: true,
  botUsername: 'malika_bot',
  mainMiniApp: true,
  groupLinkCreated: true,
  groups: 1,
  addresses: 1,
  dishes: 1,
  menuCreated: true,
  deliveryFeeSet: true,
}

export function today(overrides: Partial<Today> = {}): Today {
  return { date: '2026-12-05', menu: null, orders: 0, total: 0, addresses: [], personalOrders: 0, next: null, ...overrides }
}
