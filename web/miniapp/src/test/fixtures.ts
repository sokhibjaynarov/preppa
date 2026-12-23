import type { DeliveryTerms, Dish, DishSet, Menu, MenuItem, StartChecklist, Today } from '../api/types.ts'

/** A dish row of a menu (listed, not a set). */
export function dishRow(overrides: Partial<MenuItem> & Pick<MenuItem, 'id' | 'dishId' | 'name'>): MenuItem {
  return {
    category: 'second_course',
    photoUrl: null,
    price: 30000,
    portionLimit: null,
    soldCount: 0,
    soldOut: false,
    kind: 'dish',
    setId: null,
    listed: true,
    components: [],
    ...overrides,
  }
}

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
      dishRow({ id: 11, dishId: 1, name: 'Plov', category: 'second_course', price: 30000, portionLimit: 5, soldCount: 2 }),
    ],
    posts: [],
    sellMode: 'separate',
    ...overrides,
  }
}

/** The cook's own delivery terms: by default one fixed 5 000 so'm fee, no pickup. */
export function cookTerms(overrides: Partial<DeliveryTerms> = {}): DeliveryTerms {
  return {
    mode: 'fixed',
    fixedFee: 5000,
    baseFee: 0,
    perKmFee: 0,
    maxRadiusKm: null,
    kitchen: null,
    freeFromSubtotal: null,
    freeFromPortions: null,
    freeWithinKm: null,
    pickup: { enabled: false, text: null, landmark: null, note: null, point: null },
    configured: true,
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
  deliveryConfigured: true,
}

export function today(overrides: Partial<Today> = {}): Today {
  return { date: '2026-12-05', menu: null, orders: 0, total: 0, addresses: [], personalOrders: 0, pickupOrders: 0, taxiOrders: 0, next: null, upcoming: [], stillOpen: [], ...overrides }
}

export const bread: Dish = { ...plov, id: 3, name: 'Non', category: 'other', price: 4000, defaultLimit: null, description: null }

/** "Tushlik set": Plov + 2 Non for 36 000 (38 000 apart). */
export const lunchSet: DishSet = {
  id: 40,
  name: 'Tushlik set',
  description: null,
  photoUrl: null,
  price: 36000,
  defaultLimit: 12,
  archived: false,
  items: [
    { dishId: 1, name: 'Plov', category: 'second_course', price: 30000, qty: 1, archived: false, photoUrl: null },
    { dishId: 3, name: 'Non', category: 'other', price: 4000, qty: 2, archived: false, photoUrl: null },
  ],
  separateSum: 38000,
  saving: 2000,
  hasArchivedDish: false,
}

/** The set's menu row (id 21) with its composition copy. */
export function setRow(overrides: Partial<MenuItem> = {}): MenuItem {
  return dishRow({
    id: 21,
    dishId: null,
    name: 'Tushlik set',
    category: null,
    price: 36000,
    kind: 'set',
    setId: 40,
    components: [
      { dishId: 1, name: 'Plov', qty: 1 },
      { dishId: 3, name: 'Non', qty: 2 },
    ],
    ...overrides,
  })
}
