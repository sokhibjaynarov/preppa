import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { shot } from './support.ts'
import { customerMenu, customerOrder, customerSetItem, me, menuDay, menuDays } from '../src/test/customerFixtures.ts'
import { doneChecklist, menu, plov, salad, today } from '../src/test/fixtures.ts'

// Step 18 (English): English labels run longer than Uzbek ones, so the main screens keep the layout contract in English
// too, at 390 and 360 px (nothing outside its card, no overlap, no sideways scroll, 44 px buttons, tab labels not cut).
// English is never taken from Telegram (the launch says `language_code: uz`): it comes from the saved language, the
// customer's `/api/customer/me` and the cook's settings. With SCREENS_DIR set, the 390 px WebKit screens are saved
// (`en-…`) for the landing page.

const card = { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' }

const tabButton = (page: Page, name: string) => page.getByRole('navigation').getByRole('button', { name, exact: true })

/** 44 px or more for every button of the screen's main area. */
async function expectTapTargets(page: Page, where: string) {
  const small = await page.locator('main button:visible').evaluateAll((buttons) =>
    buttons.map((b) => ({ text: (b.textContent ?? '').trim().slice(0, 30), height: b.getBoundingClientRect().height })).filter((b) => b.height < 44),
  )
  expect(small, where).toEqual([])
}

/** The tab bar's labels are shown whole: none is clipped or wider than its tab. */
async function expectTabLabelsFit(page: Page, where: string) {
  const cut = await page.getByRole('navigation').locator('button').evaluateAll((buttons) =>
    buttons
      .map((b) => ({ text: (b.textContent ?? '').trim(), overflow: [b, ...b.querySelectorAll('*')].some((e) => e.scrollWidth > e.clientWidth + 0.5 && e.clientWidth > 0) }))
      .filter((b) => b.overflow),
  )
  expect(cut, where).toEqual([])
}

// --- Customer: menu → cart → order ---

const english = me({ cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', card }, user: { firstName: 'Aziz', phone: '+998901234567', language: 'en' } })
const deadlineAt = new Date(Date.now() + 2 * 3600_000 + 41 * 60_000).toISOString()
const longSet = customerSetItem({ id: 22, setId: 41, name: 'Big family lunch set: plov, salad and bread', price: 90000, separateSum: 96000, saving: 6000, remaining: null })
const customerMenuBody = customerMenu({ deadlineAt, sellMode: 'mixed', items: [customerSetItem(), longSet, ...customerMenu().items] })
const placed = customerOrder({
  menuDate: '2026-12-08',
  paymentMethod: 'card',
  items: [{ menuItemId: 11, dishId: 1, name: 'Plov', qty: 1, unitPrice: 30000, lineTotal: 30000 }],
  subtotal: 30000,
  deliveryFee: 5000,
  total: 35000,
  receipts: [],
  receiptAttemptsLeft: 5,
})

async function openCustomer(page: Page, width: number) {
  await openApp(
    page,
    width,
    {
      '/api/customer/me': english,
      '/api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', deadlineAt })]),
      '/api/customer/menus/5': customerMenuBody,
      '/api/customer/addresses': [],
      '/api/customer/orders/40': placed,
    },
    { roles: [], query: '&m=5', writes: { 'POST /api/customer/menus/5/orders': { order: placed } } },
  )
  await expect(page.getByRole('heading', { name: "Today's menu" })).toBeVisible()
}

/** Telegram's own MainButton ("Order — …", "Confirm — …"): press it the way Telegram does. */
async function pressMainButton(page: Page) {
  await page.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'main_button_pressed', eventData: {} }), '*'))
}

// --- Cook: Today, Orders, More, Settings, New menu ---

const settings = {
  displayName: 'Malika',
  photoUrl: null,
  district: 'Chilonzor',
  workDays: [1, 2, 3, 4, 5],
  defaultDeadline: '10:30',
  defaultDeliveryFrom: '12:30',
  defaultDeliveryTo: '13:30',
  cardNumber: '8600123456789012',
  cardHolder: 'Malika Karimova',
  cardBank: 'Uzcard',
  language: 'en',
  notifyEachOrder: true,
  defaultDeliveryFee: 5000,
  defaultDeliveryFeeSet: true,
  subscription: { status: 'trial', trialEndsAt: '2027-03-01T00:00:00Z', paidUntil: null },
}

const open = menu({ id: 5, date: '2026-12-08', status: 'open', deadlineAt: new Date(Date.now() + 3600_000).toISOString() })
const cookOrder = {
  id: 40, menuId: 5, customerId: 21, customerName: 'Aziz', customerPhone: '+998901234567', addressId: 3, addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: 'Amir Temur 1', entrance: null, floor: '3', apartment: null, landmark: null, note: null },
  status: 'accepted', items: [{ menuItemId: 11, dishId: 1, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }],
  subtotal: 60000, deliveryFee: 5000, discount: 0, total: 1265000, paymentMethod: 'card', paidStatus: 'unpaid', comment: 'No onions, please', createdAt: '2026-12-08T05:12:00Z', paid: 0, receipt: 'pending',
}
const cook: Record<string, unknown> = {
  '/api/cook/today': today({
    date: '2026-12-08',
    menu: open,
    orders: 128,
    total: 12_650_000,
    personalOrders: 4,
    addresses: [
      {
        addressId: 3, name: 'IT Park, business center on Mirzo Ulugbek street', orders: 17,
        bonuses: [
          { ruleId: 1, type: 'free_delivery', threshold: 20, reached: false, remaining: 3, giftText: null, discountPercent: null },
          { ruleId: 2, type: 'gift', threshold: 30, reached: false, remaining: 13, giftText: 'Fruit compote for everyone', discountPercent: null },
          { ruleId: 3, type: 'discount', threshold: 10, reached: true, remaining: 0, giftText: null, discountPercent: 10 },
        ],
      },
    ],
  }),
  '/api/cook/start': doneChecklist,
  '/api/cook/dishes': [plov, salad],
  '/api/cook/menus': [open],
  '/api/cook/menus/5': open,
  '/api/cook/menus/5/orders': { orders: [cookOrder], dishes: [{ menuItemId: 11, name: 'Plov', qty: 2 }], addresses: [{ addressId: 3, name: 'IT Park', orders: 1, total: 1265000 }] },
  '/api/cook/settings': settings,
  '/api/cook/groups': [],
  '/api/cook/addresses': [],
}

async function openCook(page: Page, width: number) {
  await openApp(page, width, cook)
  await expect(page.getByRole('heading', { name: 'Today' })).toBeVisible()
}

for (const width of WIDTHS) {
  test.describe(`English ${width}px`, () => {
    test('customer: menu → cart → order, in English', async ({ page, browserName }) => {
      await openCustomer(page, width)
      await expect(page.locator('html')).toHaveAttribute('lang', 'en')
      await expect(page.getByText('Orders close in')).toBeVisible()
      await expectLayout(page, 'menu (en)')
      await expectTapTargets(page, 'menu (en)')
      await expectTabLabelsFit(page, 'menu (en)')
      await shot(page, width, browserName, 'en-01-customer-menu')

      await page.getByRole('button', { name: 'Plov: add' }).click()
      await pressMainButton(page)
      await expect(page.getByRole('heading', { name: 'Cart' })).toBeVisible()
      await page.getByRole('radio', { name: 'Card' }).check({ force: true })
      await expect(page.getByText('8600 0000 0000 0007')).toBeVisible()
      await expect(page.getByText('Dishes: 30,000 UZS')).toBeVisible()
      await expectLayout(page, 'cart (en)')
      await expectTapTargets(page, 'cart (en)')
      await shot(page, width, browserName, 'en-02-customer-cart')

      await pressMainButton(page)
      await expect(page.getByText('Your order is placed')).toBeVisible()
      await expect(page.getByRole('region', { name: 'Receipt photo' })).toBeVisible()
      await expectLayout(page, 'order (en)')
      await expectTapTargets(page, 'order (en)')
      await shot(page, width, browserName, 'en-03-customer-order')
    })

    test('customer: profile with the three languages, each in its own language', async ({ page }) => {
      await openCustomer(page, width)
      await tabButton(page, 'Profile').click()
      await expect(page.getByRole('heading', { name: 'Profile' })).toBeVisible()
      const picker = page.getByLabel('Language')
      await expect(picker).toHaveValue('en')
      expect(await picker.locator('option').allTextContents()).toEqual(["O'zbekcha", 'Русский', 'English'])
      await expectLayout(page, 'profile (en)')
    })

    test('cook: Today, Orders and More fit in English', async ({ page, browserName }) => {
      await openCook(page, width)
      await expect(page.locator('html')).toHaveAttribute('lang', 'en')
      await expect(page.getByRole('button', { name: 'Close orders now' })).toBeVisible()
      await expect(page.getByText('12,650,000', { exact: true })).toBeVisible()
      await expectLayout(page, 'Today (en)')
      await expectTapTargets(page, 'Today (en)')
      await expectTabLabelsFit(page, 'Today (en)')
      await shot(page, width, browserName, 'en-04-cook-today')

      await tabButton(page, 'Orders').click()
      await expect(page.getByRole('heading', { name: 'Orders', level: 1 })).toBeVisible()
      await expect(page.getByRole('button', { name: 'View receipt' })).toBeVisible()
      await expectLayout(page, 'Orders (en)')
      await expectTapTargets(page, 'Orders (en)')
      await shot(page, width, browserName, 'en-05-cook-orders')

      await tabButton(page, 'More').click()
      await expect(page.getByRole('heading', { name: 'More' })).toBeVisible()
      await expectLayout(page, 'More (en)')
    })

    test('cook: Settings fits in English', async ({ page }) => {
      await openCook(page, width)
      await tabButton(page, 'More').click()
      await page.getByText('Settings', { exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Settings' })).toBeVisible()
      await expect(page.getByLabel('Language')).toHaveValue('en')
      await expectLayout(page, 'Settings (en)')
    })

    test('cook: New menu fits in English', async ({ page }) => {
      await openCook(page, width)
      await tabButton(page, 'Menu').click()
      await page.getByRole('button', { name: 'New menu' }).first().click()
      await expect(page.getByRole('heading', { name: 'New menu' })).toBeVisible()
      await expect(page.getByLabel('Order deadline')).toBeVisible()
      await expect(page.getByLabel('Delivery starts')).toBeVisible()
      await expectLayout(page, 'New menu (en)')
    })
  })
}
