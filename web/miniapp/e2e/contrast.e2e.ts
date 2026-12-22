import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { openApp } from './kit.ts'
import { catalogDishes, customerMenu, customerOrder, customerSetItem, deliveryTerms, home, itPark, me, menuDay, menuDays } from '../src/test/customerFixtures.ts'
import { bread, dishRow, doneChecklist, lunchSet, menu, plov, salad, today } from '../src/test/fixtures.ts'
import { telegramThemes } from '../src/test/telegramThemes.ts'

// Contrast as the browser paints it (WCAG 2.1 AA) in every default Telegram theme: each text on a screen has 4.5:1 on what
// is really under it, each icon and each border of a field 3:1. telegram/theme.ts makes the colors; this looks for a
// component that puts one of them on a ground it was not made for. The themes change as they do in Telegram, by its event.

test.skip(({ browserName }) => browserName !== 'chromium', 'the colors are the same in every engine')
test.slow()

/** Everything on the screen that is too weak, in words. */
function weakSpots(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const canvas = document.createElement('canvas')
    canvas.width = 1
    canvas.height = 1
    const context = canvas.getContext('2d', { willReadFrequently: true })!
    /** The browser itself paints the layers one over another, so any CSS color will do. The last one may be faded. */
    const paint = (layers: string[], fade = 1) => {
      context.clearRect(0, 0, 1, 1)
      layers.forEach((layer, index) => {
        context.globalAlpha = index === layers.length - 1 ? fade : 1
        context.fillStyle = layer
        context.fillRect(0, 0, 1, 1)
      })
      context.globalAlpha = 1
      return context.getImageData(0, 0, 1, 1).data
    }
    const alpha = (color: string) => paint([color])[3]!
    const luminance = (color: Uint8ClampedArray) => {
      const [red, green, blue] = [...color.slice(0, 3)].map((channel) => channel / 255).map((value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4))
      return 0.2126 * red! + 0.7152 * green! + 0.0722 * blue! + 0.05
    }

    /** The backgrounds under an element from the first solid one up to its own; a gradient has a stack for each of its ends. */
    const grounds = (element: Element | null): string[][] => {
      let stacks: string[][] = [[]]
      for (let current = element; current; current = current.parentElement) {
        const { backgroundColor, backgroundImage } = getComputedStyle(current)
        const ends = backgroundImage.startsWith('linear-gradient') ? backgroundImage.match(/(?:rgba?|color|oklab|oklch|lab)\([^()]*\)/g) : null
        const layers = ends ?? (alpha(backgroundColor) > 0 ? [backgroundColor] : [])
        if (layers.length === 0) continue
        stacks = layers.flatMap((layer) => stacks.map((stack) => [layer, ...stack]))
        if (alpha(layers[0]!) === 255) return stacks
      }
      return stacks.map((stack) => ['Canvas', ...stack])
    }
    const contrast = (color: string, stacks: string[][], fade = 1) =>
      Math.min(
        ...stacks.map((stack) => {
          const [darker, lighter] = [luminance(paint([...stack, color], fade)), luminance(paint(stack))].sort((a, b) => a - b)
          return lighter! / darker!
        }),
      )

    const found = new Map<string, number>()
    const check = (what: string, element: Element, color: string, least: number, on = element) => {
      if (alpha(color) === 0) return
      let fade = 1
      for (let current: Element | null = element; current; current = current.parentElement) fade *= Number(getComputedStyle(current).opacity)
      const ratio = contrast(color, grounds(on), fade)
      // This canvas rounds every layer.
      if (ratio < least - 0.03) found.set(`${what} (${element.className.toString().slice(0, 60) || element.tagName})`, ratio)
    }
    const shown = (element: Element) =>
      element.checkVisibility({ visibilityProperty: true, opacityProperty: true }) && !element.closest(':disabled, [aria-disabled=true], option, .sr-only')

    const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    while (texts.nextNode()) {
      const text = texts.currentNode.textContent!.trim()
      const parent = texts.currentNode.parentElement!
      if (text && !parent.closest('script, style') && shown(parent)) check(`"${text.slice(0, 40)}"`, parent, getComputedStyle(parent).color, 4.5)
    }
    for (const icon of document.querySelectorAll('svg')) if (shown(icon)) check('an icon', icon, getComputedStyle(icon).color, 3)
    for (const field of document.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>('input, textarea, select')) {
      if (!shown(field) || field.matches('[type=checkbox], [type=radio], [type=file]')) continue
      if (field.value) check(`the value "${field.value.slice(0, 40)}"`, field, getComputedStyle(field).color, 4.5)
      else if (field.matches('[placeholder]')) check('a placeholder', field, getComputedStyle(field, '::placeholder').color, 4.5)
    }
    for (const box of document.querySelectorAll('[class*="border-tg-control"]')) {
      if (!shown(box)) continue
      check('a border, from inside', box, getComputedStyle(box).borderTopColor, 3)
      check('a border, from outside', box, getComputedStyle(box).borderTopColor, 3, box.parentElement!)
    }
    return [...found].map(([what, ratio]) => `${ratio.toFixed(2)}: ${what}`)
  })
}

async function expectReadable(page: Page, where: string): Promise<void> {
  const weak: string[] = []
  for (const [name, theme] of telegramThemes) {
    const color = await page.evaluate(async (params) => {
      const heard = new Promise((resolve) => window.addEventListener('message', resolve, { once: true }))
      window.postMessage(JSON.stringify({ eventType: 'theme_changed', eventData: { theme_params: params } }), '*')
      await heard
      return getComputedStyle(document.body).backgroundColor
    }, theme)
    expect(color, `${name} is on`).toBe(`rgb(${[1, 3, 5].map((start) => Number.parseInt(theme.bg_color!.slice(start, start + 2), 16)).join(', ')})`)
    weak.push(...(await weakSpots(page)).map((spot) => `${name}: ${spot}`))
  }
  expect(weak, where).toEqual([])
}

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
}

test('customer: the menu, a set and the cart', async ({ page }) => {
  await openApp(page, 390, customer, { roles: [], query: '&m=5' })
  await expect(heading(page, 'Katta set')).toBeVisible()
  await page.getByRole('button', { name: "Plov: qo'shish" }).click()
  await expectReadable(page, 'the menu')

  await page.getByRole('button', { name: "Tushlik set: tarkibini ko'rish" }).click()
  await expect(heading(page, 'Tarkibi')).toBeVisible()
  await expectReadable(page, 'a set')
  await page.getByRole('button', { name: 'Menyu', exact: true }).click()
  await expect(heading(page, 'Katta set')).toBeVisible()

  await pressMainButton(page)
  await expect(heading(page, 'Savat')).toBeVisible()
  await expect(page.getByText('Yetkazib bera olmaymiz')).toBeVisible()
  await page.locator('label').filter({ hasText: /^Karta$/ }).click()
  await page.getByRole('button', { name: 'Manzilni almashtirish' }).click()
  await expect(page.getByRole('button', { name: /IT Park/ })).toBeVisible()
  await expectReadable(page, 'the cart')
})

test('customer: the orders with the balance, an order, the profile and all dishes', async ({ page }) => {
  await openApp(page, 390, customer, { roles: [], query: '&m=5' })
  await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
  await page.getByRole('button', { name: "To'lash" }).click()
  await expect(page.getByRole('region', { name: "To'lanmagan" }).getByRole('status')).not.toBeEmpty()
  await expectReadable(page, 'the orders')

  await page.getByRole('button', { name: /Plov × 2/ }).first().click()
  await expect(page.getByText('Summa mos emas').first()).toBeVisible()
  await page.getByRole('button', { name: 'Buyurtmani bekor qilish' }).click()
  await expect(page.getByRole('button', { name: "Yo'q", exact: true })).toBeVisible()
  await expectReadable(page, 'an order')

  await page.getByRole('button', { name: 'Profil' }).click()
  await expect(page.getByText(/tasdiqlanmagan/)).toBeVisible()
  await expectReadable(page, 'the profile')

  await page.getByRole('button', { name: 'Menyu', exact: true }).click()
  await page.getByRole('button', { name: 'Barcha taomlar' }).click()
  await expect(heading(page, 'Mastava')).toBeVisible()
  await expectReadable(page, 'all dishes')
})

test('customer: no menu to order from, and nothing left to pay', async ({ page }) => {
  await openApp(
    page,
    390,
    {
      ...customer,
      '/api/customer/menus/available': menuDays([]),
      '/api/customer/orders': { orders: [customerOrder({ status: 'delivered', paidStatus: 'paid', editable: false })], nextBefore: null },
      '/api/customer/balance': { debt: 0, card },
    },
    { roles: [] },
  )
  await expect(page.getByRole('button', { name: 'Botni ochish' })).toBeVisible()
  await expectReadable(page, 'no menu')

  await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
  await expect(page.getByRole('region', { name: "Hammasi to'langan" })).toBeVisible()
  await expectReadable(page, 'the orders, all paid')
})

// --- Courier: a page of its own, outside Telegram, in the plain colors of the phone's light or dark mode ---

const stop = {
  addressId: 11, kind: 'shared', name: 'IT Park', lat: null, lng: null, addressText: "Mirzo Ulug'bek 1", entrance: '2', floor: '3', apartment: null, landmark: 'Makro',
  note: 'Domofon 12', contactName: 'Kotiba Zuhra', phone: '+998909998877', cash: 55_000,
  orders: [
    { id: 101, customerName: 'Dilnoza', lines: [{ name: 'Plov', qty: 1 }], status: 'preparing', cash: true, remaining: 35_000, marked: null },
    { id: 102, customerName: 'Sardor', lines: [{ name: 'Salat', qty: 2 }], status: 'delivered', cash: false, remaining: 0, marked: null },
    { id: 103, customerName: 'Bobur', lines: [{ name: 'Plov', qty: 2 }], status: 'on_the_way', cash: true, remaining: 20_000, marked: 20_000 },
  ],
}

for (const colorScheme of ['light', 'dark'] as const) {
  test(`the courier's page in the ${colorScheme} mode of the phone`, async ({ page }) => {
    await page.emulateMedia({ colorScheme })
    await page.setViewportSize({ width: 390, height: 844 })
    await page.route('**/api/courier/page', (route) =>
      route.fulfill({ json: { language: 'uz', cookName: 'Malika opa', courierName: 'Jasur', menuDate: '2026-12-05', expiresAt: '2026-12-06T10:00:00Z', started: true, stops: [stop] } }),
    )
    await page.goto('/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9')
    await expect(page.getByText('Domofon 12')).toBeVisible()
    await page.getByRole('button', { name: 'Butun manzil yetkazildi' }).click()
    await expect(page.getByRole('button', { name: "Yo'q", exact: true })).toBeVisible()
    expect(await weakSpots(page)).toEqual([])
    // The app's own blue, not the browser's link color (violet in Chrome's dark mode).
    await expect(page.getByRole('link', { name: /Google/ })).toHaveCSS('color', colorScheme === 'dark' ? 'rgb(127, 190, 245)' : 'rgb(25, 90, 143)')
  })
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
const customers = [row(1, 'Jasur', 70_000), row(2, 'Madina', 0)]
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
  '/api/cook/reports?granularity=day': {
    granularity: 'day', today: '2026-12-05', buckets: [bucket(3, 60_000, 60_000), bucket(4, 70_000, 30_000), bucket(5, 90_000, -10_000)], selected: bucket(5, 90_000, -10_000), averageCheck: 30_000,
    dishes: [{ dishId: 1, name: 'Plov', qty: 5, total: 150_000 }], addresses: [{ addressId: 3, name: 'IT Park', personal: false, orders: 3, total: 90_000 }], unpaid: { total: 70_000, ledgerDebt: 70_000, customers: 1 },
  },
}
const tab = (page: Page, name: string) => page.getByRole('navigation').getByRole('button', { name, exact: true }).click()

test('cook: today with the first steps, the orders and a new menu', async ({ page }) => {
  await openApp(page, 390, cook)
  await page.getByRole('region', { name: 'Boshlash' }).getByRole('button').click()
  await expectReadable(page, 'today')

  await tab(page, 'Buyurtmalar')
  await expect(page.getByText('Dilnoza').first()).toBeVisible()
  await expectReadable(page, 'the orders')

  await tab(page, 'Menyu')
  await page.getByRole('button', { name: 'Yangi menyu' }).first().click()
  await page.getByRole('checkbox', { name: 'Plov' }).check({ force: true })
  await expectReadable(page, 'a new menu')
})

test('cook: the customers, the reports and the settings', async ({ page }) => {
  await openApp(page, 390, cook)
  await tab(page, "Ko'proq")
  await page.getByText('Mijozlar', { exact: true }).click()
  await expect(page.getByText('Madina')).toBeVisible()
  await expectReadable(page, 'the customers')

  await tab(page, "Ko'proq")
  await page.getByText('Hisobotlar', { exact: true }).click()
  await expect(page.getByText('IT Park')).toBeVisible()
  await expectReadable(page, 'the reports')

  await tab(page, "Ko'proq")
  await page.getByText('Sozlamalar', { exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Sozlamalar' })).toBeVisible()
  await expectReadable(page, 'the settings')
  await page.getByRole('button', { name: /Yetkazish shartlari/ }).click()
  await expect(page.getByRole('region', { name: "Mijoz shunday ko'radi" })).toBeVisible()
  await expectReadable(page, 'the delivery terms')
})

test("cook: a phone order's problems and its refund question, and money that waits: a courier's cash, a receipt", async ({ page }) => {
  const paid = { ...order, id: 33, customerName: 'Nodira', paymentMethod: 'card', receipt: 'confirmed', receiptPaid: 65000 }
  const sent = { ...order, id: 34, customerName: 'Bobur', paymentMethod: 'card', receipt: 'pending' }
  const debt = {
    id: 1, firstName: 'Jasur', phone: '+998901234567', managedByCook: false, canMessage: true, debt: 70_000, ledgerBalance: -70_000, addressName: 'IT Park', orderCount: 8,
    lastOrderDate: '2026-12-04', unpaidOrders: [{ orderId: 91, menuId: 5, menuDate: '2026-12-04', total: 70_000, paid: 0, remaining: 70_000 }], payments: [], addresses: [],
    pendingCourierCash: 35_000, pendingCourierMenus: [{ menuId: 5, menuDate: '2026-12-04', amount: 35_000 }],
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
  await openApp(page, 390, {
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
  await expectReadable(page, 'a phone order with its problems')

  await pressBack(page)
  await page.getByRole('button', { name: /Nodira/ }).click()
  await page.getByLabel('Plov soni').fill('1')
  await pressMainButton(page)
  await expect(page.getByRole('button', { name: 'Ha, saqlash' })).toBeVisible()
  await expectReadable(page, 'the refund question')

  await pressBack(page)
  await page.getByRole('button', { name: "Chekni ko'rish" }).last().click()
  await expect(page.getByText(/Summa o'zgargan/)).toBeVisible()
  await expectReadable(page, 'a receipt')

  await pressBack(page)
  await tab(page, "Ko'proq")
  await page.getByText('Mijozlar', { exact: true }).click()
  await page.getByRole('button', { name: /Jasur/ }).click()
  await expect(page.getByRole('note')).toBeVisible()
  await expectReadable(page, "the payment form with a courier's cash")
  await page.getByRole('button', { name: /^Kuryer ekrani/ }).click()
  await expect(page.getByRole('heading', { name: 'Sardor' })).toBeVisible()
  await expectReadable(page, "the couriers' cash")
})
