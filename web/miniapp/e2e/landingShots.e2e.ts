import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { mkdirSync, writeFileSync } from 'node:fs'
import { openApp } from './kit.ts'
import { customerMenu, deliveryTerms, itPark, me } from '../src/test/customerFixtures.ts'
import { doneChecklist, dishRow, menu, today } from '../src/test/fixtures.ts'
import { en } from '../src/i18n/en.ts'
import { ru } from '../src/i18n/ru.ts'
import { uz } from '../src/i18n/uz.ts'

// The Mini App screens of the landing page (web/landing/public/shots/<lang>): the same five screens and demo data in
// each language (LANDING_LANG = uz, ru or en; en by default). Runs only with LANDING_SHOTS_DIR set, in WebKit (the e2e's
// iOS engine):
//
//   LANDING_LANG=uz LANDING_SHOTS_DIR=/tmp/shots/uz npx playwright test landingShots --project=webkit
//   node ../landing/scripts/shots.mjs /tmp/shots/uz uz
//
// Each screen is 390×844 at 2x: the Mini App between Telegram's top bar ("× Close" / "‹ Back", the kitchen name) and,
// on the customer screens, the blue MainButton with the text the app asked Telegram for. Telegram draws those bars
// itself, so this file draws them around the app's own screenshot. No screen shows a phone number.

const dir = process.env.LANDING_SHOTS_DIR
const lang = (process.env.LANDING_LANG ?? 'en') as 'uz' | 'ru' | 'en'
const texts = { uz, ru, en }[lang]
/** The demo kitchen, Telegram's own bar words and the dishes, as the earlier uz/ru captures had them. */
const demo = {
  uz: { kitchen: 'Malika opa oshxonasi', close: 'Yopish', back: 'Orqaga', dishes: ["Lag'mon", 'Mastava', 'Osh', 'Achchiq-chuchuk', 'Kompot'], lagman: "Qo'lda cho'zilgan" },
  ru: { kitchen: 'Кухня Малики', close: 'Закрыть', back: 'Назад', dishes: ['Лагман', 'Мастава', 'Плов', 'Ачичук', 'Компот'], lagman: 'Лапша ручной вытяжки' },
  en: { kitchen: "Malika's Kitchen", close: 'Close', back: 'Back', dishes: ['Lagman', 'Mastava', 'Plov', 'Achichuk salad', 'Compote'], lagman: 'Hand-pulled noodles' },
}[lang]
const [LAGMAN, MASTAVA, PLOV, ACHICHUK, COMPOTE] = demo.dishes as [string, string, string, string, string]
const KITCHEN = demo.kitchen
/** Today in Tashkent, so the customer sees "today's menu" whenever the screens are taken. */
const DAY = new Date(Date.now() + 5 * 3600_000).toISOString().slice(0, 10)
/** The page's clock stands at 05:30 Tashkent: orders close at 10:30, before the delivery, at whatever hour the pictures are taken. */
const NOW = new Date(`${DAY}T00:30:44Z`)
const DEADLINE = `${DAY}T05:30:00Z`
/** "53 000" / "53,000": the sum as the app writes it, whatever the group separator. */
const sum = (thousands: number) => new RegExp(`${thousands}\\D?000`)
const TOP_BAR = 44
const BOTTOM_BAR = 82
const HEIGHT = 844

test.skip(!dir, 'LANDING_SHOTS_DIR is not set')
test.use({ deviceScaleFactor: 2 })

/** Telegram's bridge: keeps the MainButton text the app sets, so the drawn button says what the app asked for. */
async function recordMainButton(page: Page) {
  await page.addInitScript(() => {
    const state = window as unknown as { __mainButton: string | null }
    state.__mainButton = null
    const proxy = {
      postEvent(type: string, data: string) {
        if (type !== 'web_app_setup_main_button') return
        const params = JSON.parse(data || '{}') as { is_visible?: boolean; text?: string }
        state.__mainButton = params.is_visible === false ? null : (params.text ?? state.__mainButton)
      },
    }
    // kit.ts sets its own no-op bridge later: keep this one.
    Object.defineProperty(window, 'TelegramWebviewProxy', { get: () => proxy, set: () => {}, configurable: true })
  })
}

const escape = (text: string) => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')

/** Screenshots the app at its size inside Telegram, then draws Telegram's bars around it and saves `<name>.png`. */
async function save(page: Page, name: string, top: 'close' | 'back', withButton: boolean) {
  const mainButton = withButton ? await page.evaluate(() => (window as unknown as { __mainButton: string | null }).__mainButton) : null
  if (withButton) expect(mainButton, `${name}: MainButton text`).toBeTruthy()
  const appHeight = HEIGHT - TOP_BAR - (mainButton ? BOTTOM_BAR : 0)
  await page.setViewportSize({ width: 390, height: appHeight })
  await page.evaluate(() => window.scrollTo(0, 0))
  await page.waitForTimeout(300)
  // A Russian or English picture shows no Uzbek word: the mock data is written in the page's language too.
  if (lang !== 'uz') await expect(page.locator('body'), name).not.toContainText(/so['’ʻ]m|qavat|buyurtma|taom/i)
  const app = (await page.screenshot()).toString('base64')

  const left = top === 'close' ? `<span class="x">✕</span>${escape(demo.close)}` : `<span class="lt">‹</span>${escape(demo.back)}`
  const html = `<!doctype html><html><head><style>
    * { box-sizing: border-box; margin: 0; }
    body { width: 390px; height: ${HEIGHT}px; overflow: hidden; background: #fff; font-family: "Noto Sans", system-ui, sans-serif; -webkit-font-smoothing: antialiased; }
    .top { position: relative; height: ${TOP_BAR}px; background: #f8f8f8; border-bottom: 1px solid #dadada; display: flex; align-items: center; }
    .left { position: absolute; left: 14px; color: #007aff; font-size: 17px; display: flex; align-items: center; gap: 6px; }
    .x { font-size: 14px; font-weight: 700; } .lt { font-size: 22px; line-height: 1; margin-top: -3px; }
    .title { width: 100%; text-align: center; font-size: 16px; font-weight: 600; color: #000; }
    .dots { position: absolute; right: 14px; color: #007aff; font-size: 20px; letter-spacing: 1px; margin-top: -8px; }
    img { display: block; width: 390px; height: ${appHeight}px; }
    .bottom { height: ${BOTTOM_BAR}px; background: #f2f2f7; border-top: 1px solid #dbdbdb; padding: 8px 14px 0; }
    .button { height: 50px; border-radius: 12px; background: #007aff; color: #fff; font-size: 17px; font-weight: 600; display: flex; align-items: center; justify-content: center; }
  </style></head><body>
    <div class="top"><span class="left">${left}</span><span class="title">${escape(KITCHEN)}</span><span class="dots">···</span></div>
    <img src="data:image/png;base64,${app}" alt="">
    ${mainButton ? `<div class="bottom"><div class="button">${escape(mainButton)}</div></div>` : ''}
  </body></html>`

  const frame = await page.context().newPage()
  await frame.setViewportSize({ width: 390, height: HEIGHT })
  await frame.setContent(html)
  await frame.locator('img').evaluate((img: HTMLImageElement) => img.decode())
  await frame.evaluate(() => document.fonts.ready)
  mkdirSync(dir!, { recursive: true })
  writeFileSync(`${dir}/${name}.png`, await frame.screenshot())
  await frame.close()
  await page.setViewportSize({ width: 390, height: HEIGHT })
}

// --- Customer: the menu and the cart (the same dishes and sums in every language) ---

const lagman = { id: 11, dishId: 1, name: LAGMAN, description: demo.lagman, category: 'first_course' as const, photoUrl: null, price: 32000, remaining: 22, soldOut: false }
const mastava = { id: 12, dishId: 2, name: MASTAVA, description: null, category: 'first_course' as const, photoUrl: null, price: 28000, remaining: 19, soldOut: false }
const plov = { id: 13, dishId: 3, name: PLOV, description: null, category: 'second_course' as const, photoUrl: null, price: 35000, remaining: 14, soldOut: false }
const achichuk = { id: 14, dishId: 4, name: ACHICHUK, description: null, category: 'salad' as const, photoUrl: null, price: 12000, remaining: null, soldOut: false }
const compote = { id: 15, dishId: 5, name: COMPOTE, description: null, category: 'drink' as const, photoUrl: null, price: 6000, remaining: null, soldOut: false }

const customer = me({
  cook: { name: KITCHEN, photoUrl: null, botUsername: 'malika_bot', card: { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' }, delivery: deliveryTerms() },
  user: { firstName: 'Aziz', phone: null, language: lang },
  // A floor of digits only: the app writes the word for it in the page's language.
  profile: { id: 9, address: { ...itPark, floor: '3' }, canMessage: true, remindersEnabled: false },
})
const customerMenuBody = customerMenu({
  date: DAY,
  deadlineAt: DEADLINE,
  deliveryFrom: `${DAY}T07:30:00Z`,
  deliveryTo: `${DAY}T08:30:00Z`,
  items: [lagman, mastava, plov, achichuk, compote],

})

test(`landing: customer menu and cart (${lang})`, async ({ page, browserName }) => {
  test.skip(browserName !== 'webkit', 'the landing screens come from WebKit')
  await page.clock.setFixedTime(NOW)
  await recordMainButton(page)
  await openApp(page, 390, { '/api/customer/me': customer, '/api/customer/menus/5': customerMenuBody, '/api/customer/addresses': [] }, { roles: [], query: '&m=5' })
  await expect(page.getByRole('heading', { name: texts.custMenuTitle })).toBeVisible()
  await expect(page.getByRole('region', { name: texts.custDeliveryTermsTitle })).toBeVisible()
  for (const dish of [PLOV, ACHICHUK, COMPOTE]) await page.getByRole('button', { name: texts.custAddLabel.replace('{name}', dish) }).click()
  await expect.poll(() => page.evaluate(() => (window as unknown as { __mainButton: string | null }).__mainButton)).toMatch(sum(53))
  await save(page, 'cust-menu', 'close', true)

  await page.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'main_button_pressed', eventData: {} }), '*'))
  await expect(page.getByRole('heading', { name: texts.custCartTitle })).toBeVisible()
  await expect.poll(() => page.evaluate(() => (window as unknown as { __mainButton: string | null }).__mainButton)).toMatch(sum(58))
  await save(page, 'cust-cart', 'back', true)
})

// --- Cook: Today, Summary, Customers ---

const open = menu({
  id: 5,
  date: DAY,
  status: 'open',
  deadlineAt: DEADLINE,
  deliveryFrom: `${DAY}T07:30:00Z`,
  deliveryTo: `${DAY}T08:30:00Z`,
  items: [
    dishRow({ id: 11, dishId: 1, name: LAGMAN, category: 'first_course', price: 32000, portionLimit: 25, soldCount: 3 }),
    dishRow({ id: 12, dishId: 2, name: MASTAVA, category: 'first_course', price: 28000, portionLimit: 20, soldCount: 1 }),
    dishRow({ id: 13, dishId: 3, name: PLOV, category: 'second_course', price: 35000, portionLimit: 20, soldCount: 6 }),
    dishRow({ id: 14, dishId: 4, name: ACHICHUK, category: 'salad', price: 12000, soldCount: 2 }),
    dishRow({ id: 15, dishId: 5, name: COMPOTE, category: 'drink', price: 6000, soldCount: 3 }),
  ],
})

const line = (menuItemId: number, name: string, qty = 1) => ({ menuItemId, name, qty })
const order = (orderId: number, customerName: string, items: ReturnType<typeof line>[], total: number) => ({
  orderId, customerName, items, comment: null, total, paymentMethod: 'cash' as const, paidStatus: 'unpaid' as const, late: false,
})
const sharedStop = (addressId: number, name: string, packing: ReturnType<typeof order>[]) => ({
  addressId, kind: 'shared' as const, name, lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null,
  contactName: null, contactPhone: null, orders: packing.length, total: packing.reduce((sum, o) => sum + o.total, 0), cash: 0, packing,
})
const summary = {
  menuId: 5,
  date: DAY,
  status: 'open',
  final: false,
  orders: 8,
  total: 427000,
  sets: [],
  kitchen: [
    { dishId: 1, name: LAGMAN, qty: 3, sources: [{ setName: null, qty: 3 }] },
    { dishId: 2, name: MASTAVA, qty: 1, sources: [{ setName: null, qty: 1 }] },
    { dishId: 3, name: PLOV, qty: 6, sources: [{ setName: null, qty: 6 }] },
    { dishId: 4, name: ACHICHUK, qty: 2, sources: [{ setName: null, qty: 2 }] },
    { dishId: 5, name: COMPOTE, qty: 3, sources: [{ setName: null, qty: 3 }] },
  ],
  addresses: [
    sharedStop(3, 'IT Park', [
      order(1, 'Aziz', [line(13, PLOV), line(15, COMPOTE)], 46000),
      order(2, 'Otabek', [line(13, PLOV), line(11, LAGMAN)], 72000),
      order(3, 'Dilnoza', [line(12, MASTAVA), line(14, ACHICHUK)], 45000),
    ]),
    sharedStop(4, 'Kapitalbank', [
      order(4, 'Kamola', [line(13, PLOV), line(15, COMPOTE)], 46000),
      order(5, 'Jasur', [line(13, PLOV), line(11, LAGMAN)], 72000),
      order(6, 'Gulnora', [line(13, PLOV)], 40000),
      order(7, 'Sardor', [line(11, LAGMAN), line(15, COMPOTE)], 43000),
    ]),
  ],
}

const customerRow = (id: number, firstName: string, debt: number) => ({
  id, userId: 100 + id, firstName, phone: null, addressId: 3, managedByCook: false, debt, ledgerBalance: -debt, canMessage: true,
  addressName: 'IT Park', orderCount: 8, lastOrderDate: DAY,
})
const customers = [
  customerRow(1, 'Gulnora', 382000), customerRow(2, 'Kamola', 379000), customerRow(3, 'Aziz', 266000), customerRow(4, 'Jasur', 214000),
  customerRow(5, 'Dilnoza', 205000), customerRow(6, 'Nodira opa', 136000), customerRow(7, 'Sardor', 118000), customerRow(8, 'Otabek', 52000),
  customerRow(9, 'Shahzod', 0), customerRow(10, 'Bobur', 0), customerRow(11, 'Zarina', 0),
]

const settings = {
  displayName: 'Malika', photoUrl: null, district: 'Chilonzor', workDays: [1, 2, 3, 4, 5], defaultDeadline: '10:30', defaultDeliveryFrom: '12:30',
  defaultDeliveryTo: '13:30', cardNumber: null, cardHolder: null, cardBank: null, language: lang, notifyEachOrder: true,
  subscription: { status: 'trial', trialEndsAt: '2027-03-01T00:00:00Z', paidUntil: null },
}

const cook: Record<string, unknown> = {
  '/api/cook/today': today({
    date: DAY,
    menu: open,
    orders: 8,
    total: 427000,
    personalOrders: 1,
    addresses: [
      { addressId: 3, name: 'IT Park', orders: 3 },
      { addressId: 4, name: 'Kapitalbank', orders: 4 },
    ],
  }),
  '/api/cook/start': doneChecklist,
  '/api/cook/menus': [open],
  '/api/cook/menus/5': open,
  '/api/cook/menus/5/summary': summary,
  '/api/cook/customers': customers,
  '/api/cook/settings': settings,
  '/api/cook/groups': [],
  '/api/cook/addresses': [],
}

test(`landing: cook Today, Summary and Customers (${lang})`, async ({ page, browserName }) => {
  test.skip(browserName !== 'webkit', 'the landing screens come from WebKit')
  await page.clock.setFixedTime(NOW)
  await recordMainButton(page)
  await openApp(page, 390, cook)
  await expect(page.getByRole('heading', { name: texts.tabToday })).toBeVisible()
  await expect(page.getByText(sum(427)).first()).toBeVisible()
  await save(page, 'cook-bugun', 'close', false)

  await page.getByRole('button', { name: texts.summaryTitle }).first().click()
  await expect(page.getByRole('heading', { name: texts.summaryTitle })).toBeVisible()
  await expect(page.getByText('Otabek')).toBeVisible()
  await save(page, 'cook-xulosa', 'back', false)

  await page.getByRole('navigation').getByRole('button', { name: texts.tabMore, exact: true }).click()
  await page.getByText(texts.customersTitle, { exact: true }).click()
  await expect(page.getByRole('heading', { name: texts.customersTitle })).toBeVisible()
  await expect(page.getByText('Zarina')).toBeVisible()
  await save(page, 'cook-mijozlar', 'back', false)
})
