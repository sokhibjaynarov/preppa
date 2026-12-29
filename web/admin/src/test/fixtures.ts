import type {
  BillingReportResponse,
  CookActivityResponse,
  CookBotResponse,
  CookSite,
  InvoiceListItem,
  InvoiceListResponse,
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
    hasOwner: true,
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
    telegramLink: 'https://t.me/dilnoza',
    hasOwner: true,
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

export function invoice(overrides: Partial<InvoiceListItem> = {}): InvoiceListItem {
  return {
    id: 41,
    cookId: 5,
    cookName: 'Dilnoza opa',
    cookStatus: 'active',
    periodStart: '2026-11-01',
    periodEnd: '2026-12-01',
    amount: 153_000,
    monthlyPrice: 150_000,
    perOrderPrice: 1_000,
    orderCount: 3,
    status: 'pending',
    overdue: false,
    dueAt: '2026-12-07T22:00:00Z',
    paidAt: null,
    method: null,
    createdAt: '2026-11-30T22:00:00Z',
    ...overrides,
  }
}

export const invoices: InvoiceListResponse = {
  items: [
    invoice({ id: 40, cookId: 6, cookName: 'Malika', overdue: true, dueAt: '2026-11-07T22:00:00Z', periodStart: '2026-10-01', periodEnd: '2026-11-01' }),
    invoice(),
    invoice({ id: 39, cookId: 7, cookName: 'Zuhra', status: 'paid', paidAt: '2026-12-02T06:00:00Z', method: 'card' }),
  ],
  total: 3,
  page: 1,
  pageSize: 50,
}

export const billingReport: BillingReportResponse = {
  months: [
    { month: '2026-12-01', received: 151_000, billed: 0 },
    { month: '2026-11-01', received: 99_000, billed: 304_000 },
  ],
  expected: 153_000,
  arrears: 151_000,
  debtors: [{ cookId: 6, cookName: 'Malika', cookStatus: 'past_due', amount: 151_000, invoices: 1, oldestDueAt: '2026-11-07T22:00:00Z' }],
}

export const cookSite: CookSite = {
  hostSuffix: '.preppa.uz',
  slug: 'dilnoza',
  suggestion: null,
  url: 'https://dilnoza.preppa.uz',
  enabled: true,
  about: 'Uy taomlari',
  instagram: 'dilnoza.osh',
  updatedAt: '2026-12-01T05:00:00Z',
  oldSlugs: ['dilnoza-osh'],
  funnel: { visits: 1240, carts: 85, cartsOpened: 61, orders: 47 },
}

export const cookBot: CookBotResponse = {
  bot: {
    username: 'dilnoza_bot',
    status: 'active',
    hasMainWebApp: false,
    setupSteps: [
      { kind: 'webhook', done: true, lastError: null },
      { kind: 'photo', done: false, lastError: '400 PHOTO_INVALID' },
    ],
    webhook: {
      botId: 11,
      checkedAt: new Date(Date.now() - 7 * 60_000).toISOString(),
      pendingUpdateCount: 4,
      lastErrorAt: '2026-12-03T05:00:00Z',
      lastErrorMessage: 'Connection timed out',
      urlMatches: false,
      checkError: null,
    },
  },
  groups: [
    {
      id: 1,
      title: 'IT Park guruhi',
      memberCount: 42,
      botStatus: 'kicked',
      botRemovedAt: '2026-12-03T05:00:00Z',
      linkedAt: '2026-11-01T05:00:00Z',
      addressCount: 2,
      lastPost: { status: 'failed', postedAt: null, error: 'chat not found' },
    },
  ],
}