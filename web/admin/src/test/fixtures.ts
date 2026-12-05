import type {
  CookActivityResponse,
  CookDetail,
  CookListItem,
  DashboardResponse,
  Plan,
} from '../api/types.ts'

export const plans: Plan[] = [
  { id: 1, name: 'Start', monthlyPrice: 99_000, perOrderPrice: 0, trialDays: 14, active: true, cooks: 3 },
  { id: 2, name: 'Pro', monthlyPrice: 199_000, perOrderPrice: 500, trialDays: 14, active: true, cooks: 1 },
]

export const dashboard: DashboardResponse = {
  kpis: {
    activeToday: 4,
    activeWeek: 3,
    cooks: 6,
    ordersToday: 87,
    gmvToday: 3_480_000,
    mrr: 1_250_000,
    trials: 2,
    overdueCooks: 1,
    overdueAmount: 99_000,
  },
  days: [
    { date: '2026-12-02', orders: 80, gmv: 3_200_000, activeCooks: 4 },
    { date: '2026-12-03', orders: 87, gmv: 3_480_000, activeCooks: 4 },
  ],
  attention: [
    { kind: 'no_menu', cookId: 5, cookName: 'Dilnoza opa', days: 3 },
    { kind: 'payment_overdue', cookId: 6, cookName: 'Malika', amount: 99_000 },
    { kind: 'bot_removed', cookId: 6, cookName: 'Malika', group: 'IT Park', at: '2026-12-03T05:00:00Z' },
    { kind: 'errors', cookId: null, cookName: null, count: 7 },
  ],
}

export function cookItem(overrides: Partial<CookListItem> = {}): CookListItem {
  return {
    id: 5,
    name: 'Dilnoza opa',
    phone: '+998901234512',
    district: 'Chilonzor',
    status: 'trial',
    planId: null,
    planName: null,
    trialEndsAt: '2026-12-10T19:00:00Z',
    source: 'olx',
    orders7Days: 42,
    lastActivity: '2026-12-03T06:30:00Z',
    activeStreak: 3,
    platformDebt: 0,
    weeklyActive: true,
    missedMenuDays: 0,
    ...overrides,
  }
}

export function cookDetail(overrides: Partial<CookDetail> = {}): CookDetail {
  return {
    id: 5,
    name: 'Dilnoza opa',
    phone: '+998901234512',
    district: 'Chilonzor',
    status: 'trial',
    planId: 1,
    planName: 'Start',
    trialEndsAt: '2026-12-10T19:00:00Z',
    source: 'olx',
    notes: 'Tushlik 12:00 da',
    createdAt: '2026-11-20T08:00:00Z',
    photoUrl: null,
    telegramUsername: 'dilnoza',
    botUsername: 'dilnoza_oshxona_bot',
    lastActivity: '2026-12-03T06:30:00Z',
    orders7Days: 42,
    activeStreak: 3,
    platformDebt: 0,
    ...overrides,
  }
}

export const activity: CookActivityResponse = {
  days: [
    { date: '2026-12-02', orders: 20, gmv: 800_000, menuPublished: true, active: true },
    { date: '2026-12-03', orders: 22, gmv: 880_000, menuPublished: true, active: true },
  ],
  menus: [
    { id: 31, date: '2026-12-03', status: 'delivered', orders: 22, gmv: 880_000 },
    { id: 30, date: '2026-12-02', status: 'closed', orders: 20, gmv: 800_000 },
  ],
  orders: 42,
  gmv: 1_680_000,
  averageCheck: 40_000,
  uniqueCustomers: 17,
  topDishes: [{ name: 'Palov', qty: 30, revenue: 1_200_000 }],
}
