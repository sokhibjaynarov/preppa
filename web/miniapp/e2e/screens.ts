import { expect } from '@playwright/test'
import type { Page } from '@playwright/test'
import { openApp, openProfile } from './kit.ts'
import { catalogDishes, customerMenu, customerOrder, customerSetItem, deliveryTerms, home, itPark, me, menuDay, menuDays } from '../src/test/customerFixtures.ts'
import { bread, dishRow, doneChecklist, lunchSet, menu, plov, salad, today } from '../src/test/fixtures.ts'

// The main screens of the Mini App, opened one after another with everything on them that can be there at once. What is
// checked on each of them is up to the caller: its colors (contrast.e2e.ts), texts typed without a space (longTexts.e2e.ts).

/** Looks at the screen that is open now; `where` names it in a failure. */
export type Look = (page: Page, where: string) => Promise<void>

type Walk = (page: Page, width: number, look: Look) => Promise<void>

/** Telegram's own button at the bottom ("Buyurtma berish"). */
const pressMainButton = (page: Page) => page.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'main_button_pressed', eventData: {} }), '*'))

/** Telegram's own back arrow: a form has no tab bar. */
const pressBack = (page: Page) => page.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'back_button_pressed', eventData: {} }), '*'))

const heading = (page: Page, name: string | RegExp) => page.getByRole('heading', { name }).first()

// --- Customer ---

const photo = 'https://img.test/plov.jpg'
const [plovItem, salatItem] = customerMenu().items
const pickup = { text: "Amir Temur ko'chasi, 12-uy", landmark: 'Yashil darvoza', note: null, point: { lat: 41.3111, lng: 69.2797 } }
const card = { number: '8600123456789012', holder: 'Malika Karimova', bank: 'Uzcard' }
const far = { ...home, distanceKm: 9, isDefault: true }
const cardOrder = customerOrder({
  status: 'preparing',
  paymentMethod: 'card',
  receiptAttemptsLeft: 3,
  receipts: [
    { id: 2, status: 'rejected', amountAtUpload: 65000, cardLast4: '9012', cardHolder: null, rejectReason: 'Summa mos emas', createdAt: '2026-12-05T05:00:00Z', decidedAt: '2026-12-05T05:10:00Z' },
    { id: 1, status: 'rejected', amountAtUpload: 65000, cardLast4: '9012', cardHolder: null, rejectReason: null, createdAt: '2026-12-05T04:30:00Z', decidedAt: null, rejectedBySystem: true },
  ],
})
const customer: Record<string, unknown> = {
  '/api/customer/me': me({
    cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', card, delivery: deliveryTerms({ mode: 'distance', baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, freeFromPortions: 5, pickup }) },
    user: { firstName: 'Aziz', phone: null, language: 'uz' },
    profile: { id: 9, address: far, canMessage: true, remindersEnabled: true },
  }),
  '/api/customer/menus/available': menuDays([
    menuDay({ id: 5, date: '2026-12-05' }),
    menuDay({ id: 6, date: '2026-12-06', myOrderId: 41 }),
    menuDay({ id: 7, date: '2026-12-08', acceptingOrders: false, status: 'closed' }),
  ]),
  '/api/customer/menus/5': customerMenu({
    sellMode: 'mixed',
    items: [
      customerSetItem({ bonuses: ['Non'], description: "Ikki kishilik tushlik" }),
      customerSetItem({ id: 22, name: 'Katta set', soldOut: true, remaining: 0, soldOutReason: 'Non', bonuses: ['Non'] }),
      { ...plovItem!, bonuses: ['Non'] },
      { ...salatItem!, photoUrl: photo, soldOut: true, remaining: 0, bonuses: ['Non'] },
    ],
  }),
  '/api/customer/addresses': [far, itPark],
  '/api/customer/dishes': catalogDishes,
  '/api/customer/orders': { orders: [customerOrder(), customerOrder({ id: 41, status: 'cancelled' })], nextBefore: null },
  '/api/customer/orders/40': cardOrder,
  '/api/customer/balance': { debt: 65000, card },
  '/api/customer/forget': {
    cooks: ['Malika opa'],
    blockers: [
      { cook: 'Malika opa', kind: 'unpaid', amount: 65000, date: null },
      { cook: 'Malika opa', kind: 'receipt', amount: null, date: '2026-12-05' },
    ],
  },
}

const customerOrdering: Walk = async (page, width, look) => {
  await openApp(page, width, customer, { roles: [], query: '&m=5' })
  await expect(heading(page, 'Katta set')).toBeVisible()
  await page.getByRole('button', { name: "Plov: qo'shish" }).click()
  await look(page, 'the menu')

  await page.getByRole('button', { name: "Tushlik set: tarkibini ko'rish" }).click()
  await expect(heading(page, 'Tarkibi')).toBeVisible()
  await look(page, 'a set')
  await page.getByRole('button', { name: 'Menyu', exact: true }).click()
  await expect(heading(page, 'Katta set')).toBeVisible()

  await pressMainButton(page)
  await expect(heading(page, 'Savat')).toBeVisible()
  await expect(page.getByText('Yetkazib bera olmaymiz')).toBeVisible()
  await page.locator('label').filter({ hasText: /^Karta$/ }).click()
  await page.getByRole('button', { name: 'Manzilni almashtirish' }).click()
  await expect(page.getByRole('button', { name: /IT Park/ })).toBeVisible()
  await look(page, 'the cart')
}

const customerOwnPages: Walk = async (page, width, look) => {
  await openApp(page, width, customer, { roles: [], query: '&m=5' })
  await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
  await page.getByRole('button', { name: "To'lash" }).click()
  await expect(page.getByRole('region', { name: "To'lanmagan" }).getByRole('status')).not.toBeEmpty()
  await look(page, 'the orders')

  await page.getByRole('button', { name: /Plov × 2/ }).first().click()
  await expect(page.getByText('Summa mos emas').first()).toBeVisible()
  await page.getByRole('button', { name: 'Buyurtmani bekor qilish' }).click()
  await expect(page.getByRole('button', { name: "Yo'q", exact: true })).toBeVisible()
  await look(page, 'an order')

  await openProfile(page)
  await expect(page.getByText(/tasdiqlanmagan/)).toBeVisible()
  await look(page, 'the profile')
  await page.getByRole('button', { name: "Ma'lumotlarimni o'chirish" }).click()
  await expect(page.getByRole('alert').getByRole('listitem')).toHaveCount(2)
  await look(page, 'what keeps the data')

  await page.getByRole('button', { name: 'Menyu', exact: true }).click()
  await page.getByRole('button', { name: 'Barcha taomlar' }).click()
  await expect(heading(page, 'Mastava')).toBeVisible()
  await look(page, 'all dishes')
}

const customerNothingToDo: Walk = async (page, width, look) => {
  await openApp(
    page,
    width,
    {
      ...customer,
      '/api/customer/menus/available': menuDays([]),
      '/api/customer/orders': { orders: [customerOrder({ status: 'delivered', paidStatus: 'paid', editable: false })], nextBefore: null },
      '/api/customer/balance': { debt: 0, card },
    },
    { roles: [] },
  )
  await expect(page.getByRole('button', { name: 'Botni ochish' })).toBeVisible()
  await look(page, 'no menu')

  await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
  await expect(page.getByRole('region', { name: "Hammasi to'langan" })).toBeVisible()
  await look(page, 'the orders, all paid')
}

// --- Courier: a page of its own, outside Telegram ---

const stop = {
  addressId: 11, kind: 'shared', name: 'IT Park', lat: null, lng: null, addressText: "Mirzo Ulug'bek 1", entrance: '2', floor: '3', apartment: null, landmark: 'Makro',
  note: 'Domofon 12', contactName: 'Kotiba Zuhra', phone: '+998909998877', cash: 55_000,
  orders: [
    { id: 101, customerName: 'Dilnoza', lines: [{ name: 'Plov', qty: 1 }], status: 'preparing', cash: true, remaining: 35_000, marked: null },
    { id: 102, customerName: 'Sardor', lines: [{ name: 'Salat', qty: 2 }], status: 'delivered', cash: false, remaining: 0, marked: null },
    { id: 103, customerName: 'Bobur', lines: [{ name: 'Plov', qty: 2 }], status: 'on_the_way', cash: true, remaining: 20_000, marked: 20_000 },
  ],
}

/** The courier's page with the question that has to be answered open. */
export async function openCourier(page: Page, width: number): Promise<void> {
  await page.setViewportSize({ width, height: 844 })
  await page.route('**/api/courier/page', (route) =>
    route.fulfill({ json: { language: 'uz', cookName: 'Malika opa', courierName: 'Jasur', menuDate: '2026-12-05', expiresAt: '2026-12-06T10:00:00Z', started: true, stops: [stop] } }),
  )
  await page.goto('/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9')
  await expect(page.getByText('Domofon 12')).toBeVisible()
  await page.getByRole('button', { name: 'Butun manzil yetkazildi' }).click()
  await expect(page.getByRole('button', { name: "Yo'q", exact: true })).toBeVisible()
}

// --- Cook: the same building blocks, and the notes and lists of these screens ---

const settings = {
  displayName: 'Malika', photoUrl: null, district: 'Chilonzor', workDays: [1, 2, 3, 4, 5], defaultDeadline: '10:30', defaultDeliveryFrom: '12:30', defaultDeliveryTo: null,
  cardNumber: null, cardHolder: null, cardBank: null, language: 'uz', notifyEachOrder: true, subscription: { status: 'trial', trialEndsAt: '2027-03-01T00:00:00Z', paidUntil: null },
}
const open = menu({
  status: 'open',
  deadlineAt: '2099-12-05T06:00:00Z',
  items: [dishRow({ id: 11, dishId: 1, name: 'Plov', portionLimit: 20, soldCount: 3 }), dishRow({ id: 12, dishId: 2, name: 'Salat', category: 'salad', price: 12000, soldOut: true })],
})
const order = {
  id: 31, menuId: 5, customerId: 21, customerName: 'Dilnoza', customerPhone: '+998901112233', addressId: 3, addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
  status: 'accepted', items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }], subtotal: 60000, deliveryFee: 5000, discount: 0, total: 65000,
  paymentMethod: 'cash', paidStatus: 'unpaid', comment: "Piyozsiz bo'lsin", createdAt: '2026-12-05T04:00:00Z', paid: 0, fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null,
}
const row = (id: number, firstName: string, debt: number) => ({
  id, userId: 100 + id, firstName, phone: '+998901234567', addressId: 3, managedByCook: false, debt, ledgerBalance: -debt, canMessage: true, addressName: 'IT Park', orderCount: 8, lastOrderDate: '2026-12-04',
})
const customers = [row(1, 'Jasur', 70_000), row(2, 'Madina', 0), { ...row(3, 'Nodira', 0), waitingOrders: 1 }]
const bucket = (day: number, sales: number, net: number) => ({ start: `2026-12-0${day}`, end: `2026-12-0${day}`, orders: 3, sales, received: Math.max(net, 0), refunded: Math.max(-net, 0), net })
const cook: Record<string, unknown> = {
  '/api/cook/today': today({ menu: open, orders: 3, total: 97_000, addresses: [{ addressId: 3, name: 'IT Park', orders: 3 }] }),
  '/api/cook/start': { ...doneChecklist, deliveryConfigured: false, groups: 0 },
  '/api/cook/dishes': [plov, salad, { ...bread, archived: true }],
  '/api/cook/sets': [lunchSet],
  '/api/cook/menus': [open],
  '/api/cook/menus/5': open,
  '/api/cook/menus/5/orders': { orders: [order, { ...order, id: 32, customerName: 'Aziz', status: 'delivered', paidStatus: 'paid', paid: 65000 }], dishes: [{ menuItemId: 11, name: 'Plov', qty: 4 }], addresses: [] },
  '/api/cook/settings': settings,
  '/api/cook/groups': [],
  '/api/cook/addresses': [],
  '/api/cook/customers': customers,
  '/api/cook/customers?sort=debt': customers,
  '/api/cook/delivery': {
    mode: 'distance', fixedFee: 0, baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, kitchen: { lat: 41.3111, lng: 69.2797 }, freeFromSubtotal: null, freeFromPortions: 5, freeWithinKm: null,
    pickup: { enabled: true, ...pickup }, configured: true,
  },
  '/api/cook/site': {
    hostSuffix: '.preppa.uz', slug: 'malika-oshxonasi', suggestion: null, url: 'https://malika-oshxonasi.preppa.uz', enabled: true, about: 'Uy taomlari, har kuni yangi', instagram: 'malika.osh', accent: 'teal', slugLockedUntil: null,
  },
  '/api/cook/site/slug?value=aziza': { state: 'taken', suggestion: 'aziza-2' },
  '/api/cook/reports?granularity=day': {
    granularity: 'day', today: '2026-12-05', buckets: [bucket(3, 60_000, 60_000), bucket(4, 70_000, 30_000), bucket(5, 90_000, -10_000)], selected: bucket(5, 90_000, -10_000), averageCheck: 30_000,
    dishes: [{ dishId: 1, name: 'Plov', qty: 5, total: 150_000 }], addresses: [{ addressId: 3, name: 'IT Park', personal: false, orders: 3, total: 90_000 }], unpaid: { total: 70_000, ledgerDebt: 70_000, customers: 1 },
  },
}
const tab = (page: Page, name: string) => page.getByRole('navigation').getByRole('button', { name, exact: true }).click()

const cookDay: Walk = async (page, width, look) => {
  await openApp(page, width, cook)
  await page.getByRole('region', { name: 'Boshlash' }).getByRole('button').click()
  await look(page, 'today')

  await tab(page, 'Buyurtmalar')
  await expect(page.getByText('Dilnoza').first()).toBeVisible()
  await look(page, 'the orders')

  await tab(page, 'Menyu')
  await page.getByRole('button', { name: 'Yangi menyu' }).first().click()
  await page.getByRole('checkbox', { name: 'Plov' }).check({ force: true })
  await look(page, 'a new menu')
}

const cookGroups: Walk = async (page, width, look) => {
  const group = (id: number, title: string, over: Record<string, unknown> = {}) => ({
    id, chatId: -1000 - id, title, memberCount: 45, botStatus: 'administrator', linked: true, linkedAt: '2026-12-01T05:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [], ...over,
  })
  const groups = [group(1, 'IT Park tushlik buyurtmalari guruhi'), group(2, 'Kapitalbank'), group(3, 'Eski guruh', { botStatus: 'kicked', linked: false, botRemovedAt: '2026-12-02T05:00:00Z' })]
  const sent = {
    ...open,
    posts: [
      { groupId: 1, title: groups[0]!.title, status: 'failed', error: 'no answer', reason: 'no_answer' },
      { groupId: 2, title: groups[1]!.title, status: 'posted', error: null, reason: null },
    ],
  }
  await openApp(page, width, {
    ...cook,
    '/api/cook/groups': groups,
    '/api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_AbCdEfGh' },
    '/api/cook/menus': [sent],
    '/api/cook/menus/5': sent,
  })
  await tab(page, 'Menyu')
  await page.locator('main li button').first().click()
  await expect(page.getByRole('button', { name: 'Qayta yuborish' })).toBeVisible()
  await look(page, 'a menu with its posts')

  await tab(page, "Ko'proq")
  await page.getByText('Guruhlar', { exact: true }).click()
  await expect(page.getByText('Eski guruh')).toBeVisible()
  await look(page, 'the groups')
}

const cookOffice: Walk = async (page, width, look) => {
  await openApp(page, width, cook)
  await tab(page, "Ko'proq")
  await page.getByText('Mijozlar', { exact: true }).click()
  await expect(page.getByText('Madina')).toBeVisible()
  await look(page, 'the customers')

  await tab(page, "Ko'proq")
  await page.getByText('Hisobotlar', { exact: true }).click()
  await expect(page.getByText('IT Park')).toBeVisible()
  await look(page, 'the reports')

  await tab(page, "Ko'proq")
  await page.getByText('Sozlamalar', { exact: true }).click()
  await expect(page.getByRole('button', { name: /Yetkazish shartlari/ })).toBeVisible()
  await look(page, 'the settings')
  await page.getByRole('button', { name: /Yetkazish shartlari/ }).click()
  await expect(page.getByRole('region', { name: "Mijoz shunday ko'radi" })).toBeVisible()
  await look(page, 'the delivery terms')

  await pressBack(page)
  await page.getByRole('button', { name: /Saytim/ }).click()
  await page.getByLabel('Sayt nomi').fill('aziza')
  await expect(page.getByRole('button', { name: 'aziza-2 nomini olish' })).toBeVisible()
  await look(page, "the cook's site")
}

const cookMoney: Walk = async (page, width, look) => {
  const paid = { ...order, id: 33, customerName: 'Nodira', paymentMethod: 'card', receipt: 'confirmed', receiptPaid: 65000 }
  const sent = { ...order, id: 34, customerName: 'Bobur', paymentMethod: 'card', receipt: 'pending' }
  const debt = {
    id: 1, firstName: 'Jasur', phone: '+998901234567', managedByCook: false, canMessage: true, debt: 70_000, ledgerBalance: -70_000, addressName: 'IT Park', orderCount: 8,
    lastOrderDate: '2026-12-04', unpaidOrders: [{ orderId: 91, menuId: 5, menuDate: '2026-12-04', total: 70_000, paid: 0, remaining: 70_000 }], payments: [], addresses: [],
    pendingCourierCash: 35_000, pendingCourierMenus: [{ menuId: 5, menuDate: '2026-12-04', amount: 35_000 }],
    pendingReceipts: [{ orderId: 34, menuId: 5, menuDate: '2026-12-05', remaining: 65_000 }],
  }
  const link = {
    id: 7, courierName: 'Sardor', state: 'active', url: 'https://app.preppa.uz/c/x', addressIds: [3], createdAt: '2026-12-05T07:00:00Z', expiresAt: '2026-12-06T07:00:00Z', startedAt: null,
    expected: 70_000, marked: 35_000, pending: 35_000, confirmed: 0, difference: 35_000, cookMarked: 0,
    payments: [{ id: 51, orderId: 91, addressId: 3, customerName: 'Jasur', amount: 35_000, status: 'pending', createdAt: '2026-12-05T08:00:00Z' }],
  }
  const receipt = {
    id: 9, status: 'pending', amountAtUpload: 60_000, confirmedAmount: null, cardLast4: '0007', cardHolder: 'Malika', cardChanged: true, amountChanged: true, rejectReason: null,
    createdAt: '2026-12-05T06:26:00Z', decidedAt: null,
  }
  await openApp(page, width, {
    ...cook,
    '/api/cook/menus/5/orders': { orders: [paid, sent], dishes: [], addresses: [] },
    '/api/cook/customers/1/debt': debt,
    '/api/cook/menus/5/courier-links': { addresses: [{ id: 3, kind: 'shared', title: 'IT Park', orders: 2, cash: 70_000, linkId: 7, hidden: false }, { id: 4, kind: 'shared', title: 'Kapitalbank', orders: 1, cash: 0, linkId: null, hidden: false }], links: [link] },
    '/api/cook/orders/34/receipts': { order: sent, receipts: [receipt, { ...receipt, id: 8, status: 'rejected', rejectReason: 'Xira rasm' }], attemptsLeft: 3, card: null },
  })
  await tab(page, 'Buyurtmalar')
  await page.getByRole('button', { name: "Buyurtma qo'shish" }).click()
  await expect(page.getByLabel('Mijoz', { exact: true })).toBeVisible()
  await pressMainButton(page)
  await expect(page.getByText('Kamida bitta taom sonini kiriting')).toBeVisible()
  await look(page, 'a phone order with its problems')

  await pressBack(page)
  await page.getByRole('button', { name: /Nodira/ }).click()
  await page.getByLabel('Plov soni').fill('1')
  await pressMainButton(page)
  await expect(page.getByRole('button', { name: 'Ha, saqlash' })).toBeVisible()
  await look(page, 'the refund question')

  await pressBack(page)
  await page.getByRole('button', { name: "Chekni ko'rish" }).last().click()
  await expect(page.getByText(/Summa o'zgargan/)).toBeVisible()
  await look(page, 'a receipt')

  await pressBack(page)
  await tab(page, "Ko'proq")
  await page.getByText('Mijozlar', { exact: true }).click()
  await page.getByRole('button', { name: /Jasur/ }).click()
  await expect(page.getByRole('note')).toHaveCount(2)
  await look(page, "the payment form with a courier's cash and a receipt that wait")
  await page.getByRole('button', { name: /^Kuryer ekrani/ }).click()
  await expect(page.getByRole('heading', { name: 'Sardor' })).toBeVisible()
  await look(page, "the couriers' cash")
  await page.getByRole('button', { name: 'Rad etish: Jasur' }).click()
  await expect(page.getByRole('button', { name: 'Ha, rad etish' })).toBeVisible()
  await look(page, "the question before a courier's cash is rejected")
}

export const walks: Record<string, Walk> = {
  'customer: the menu, a set and the cart': customerOrdering,
  'customer: the orders with the balance, an order, the profile and all dishes': customerOwnPages,
  'customer: no menu to order from, and nothing left to pay': customerNothingToDo,
  'cook: today with the first steps, the orders and a new menu': cookDay,
  'cook: a menu with its posts, and the groups': cookGroups,
  'cook: the customers, the reports and the settings': cookOffice,
  "cook: a phone order's problems and its refund question, and money that waits: a courier's cash, a receipt": cookMoney,
}
