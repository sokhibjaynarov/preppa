import { join } from 'node:path'
import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { customerMenu, deliveryTerms, home, me } from '../src/test/customerFixtures.ts'
import { doneChecklist, menu, today } from '../src/test/fixtures.ts'

// Step 19 (delivery terms and pickup): the cook's "Yetkazish shartlari" screen (K1/K2), the customer's menu card (C1)
// and the cart's four states (C2–C5) keep the layout contract at 390 and 360 px. With SHOTS_DIR set, the 390 px
// Chromium run saves screenshots there.

const shots = process.env.SHOTS_DIR

async function shoot(page: Page, width: number, name: string) {
  if (!shots || width !== 390 || page.context().browser()?.browserType().name() !== 'chromium') return
  await page.waitForTimeout(150)
  const height = await page.evaluate(() => document.documentElement.scrollHeight)
  await page.setViewportSize({ width, height: Math.max(844, height) })
  await page.waitForTimeout(150)
  await page.screenshot({ path: join(shots, `${name}.png`) })
  await page.setViewportSize({ width, height: 844 })
}

const pickup = { text: "Amir Temur ko'chasi, 12-uy", landmark: 'Yashil darvoza, 2-qavat', note: "Tayyor bo'lganda bot yozadi", point: { lat: 41.3111, lng: 69.2797 } }
const cookTerms = {
  mode: 'distance', fixedFee: 0, baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, kitchen: { lat: 41.3111, lng: 69.2797 },
  freeFromSubtotal: null, freeFromPortions: 5, freeWithinKm: null, pickup: { enabled: true, ...pickup }, configured: true,
}
const cook: Record<string, unknown> = {
  '/api/cook/today': today({ date: '2026-12-09' }),
  '/api/cook/start': doneChecklist,
  '/api/cook/settings': { displayName: 'Malika', language: 'uz', workDays: [1, 2, 3, 4, 5], subscription: { status: 'trial' } },
  '/api/cook/delivery': cookTerms,
}

const distance = deliveryTerms({ mode: 'distance', baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, freeFromPortions: 5, pickup })
const deadlineAt = new Date(Date.now() + 2 * 3600_000).toISOString()
const plenty = customerMenu({ deadlineAt, items: customerMenu().items.map((item) => ({ ...item, remaining: null })) })

async function openCustomer(page: Page, width: number, terms = distance, distanceKm = 3.2) {
  const address = { ...home, distanceKm, isDefault: true }
  await openApp(
    page,
    width,
    {
      '/api/customer/me': me({ cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', delivery: terms }, profile: { id: 9, address, canMessage: true, remindersEnabled: false } }),
      '/api/customer/menus/5': plenty,
      '/api/customer/addresses': [address],
    },
    { roles: [], query: '&m=5' },
  )
  await expect(page.getByRole('heading', { name: 'Plov' }).first()).toBeVisible()
}

async function toCart(page: Page, qty: number) {
  await page.getByRole('button', { name: "Plov: qo'shish" }).click()
  for (let i = 1; i < qty; i++) await page.getByRole('button', { name: "Plov: bittaga ko'paytirish" }).click()
  await page.evaluate(() => {
    const telegram = (window as unknown as { Telegram?: { WebView?: { receiveEvent?: (type: string, data?: unknown) => void } } }).Telegram
    telegram?.WebView?.receiveEvent?.('main_button_pressed')
  })
  await expect(page.getByRole('heading', { name: 'Savat' })).toBeVisible()
}

for (const width of WIDTHS) {
  test.describe(`delivery ${width}px`, () => {
    test('cook: "Yetkazish shartlari" by distance, then taxi (K1, K2)', async ({ page }) => {
      await openApp(page, width, cook)
      await expect(page.getByRole('heading', { name: 'Bugun' })).toBeVisible()
      await page.getByRole('navigation').getByRole('button', { name: "Ko'proq", exact: true }).click()
      await page.getByRole('button', { name: 'Sozlamalar' }).click()
      await page.getByRole('button', { name: /Yetkazish shartlari/ }).click()
      await expect(page.getByLabel("Boshlang'ich narx (so'm)")).toHaveValue('10000')
      await expect(page.getByRole('region', { name: "Mijoz shunday ko'radi" })).toContainText('7 km gacha yetkazamiz.')
      await expectLayout(page, 'Yetkazish: masofaga qarab')
      await shoot(page, width, 'K1-cook-delivery-distance')

      await page.getByText('Taksi narxida', { exact: true }).click()
      await expect(page.getByText(/Mijoz taksi haydovchisiga o'zi to'laydi/)).toBeVisible()
      await expectLayout(page, 'Yetkazish: taksi')
      await shoot(page, width, 'K2-cook-delivery-taxi')

      // The free distance is measured from the kitchen too: its map stands under the condition.
      await page.getByLabel('Km ichida').fill('2')
      await expect(page.getByText("Oshxona nuqtasini mijozlar ko'rmaydi.")).toBeVisible()
      await expectLayout(page, 'Yetkazish: taksi, km ichida bepul')
      await shoot(page, width, 'K2-cook-delivery-taxi-free-km')
    })

    test('cook: pickup and taxi orders on the orders list', async ({ page }) => {
      const order = {
        id: 31, menuId: 5, customerId: 21, customerName: 'Dilnoza', customerPhone: '+998901112233', addressId: null, addressName: pickup.text,
        address: { kind: 'shared', name: pickup.text, lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
        status: 'preparing', items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }], subtotal: 60000, deliveryFee: 0, discount: 0,
        total: 60000, paymentMethod: 'cash', paidStatus: 'unpaid', comment: null, createdAt: '2026-12-09T04:00:00Z', paid: 0,
        fulfillment: 'pickup', deliveryKm: null, customerPaysDriver: false, readyAt: null,
      }
      const taxi = { ...order, id: 32, customerName: 'Aziz', addressId: 30, addressName: 'Uy', fulfillment: 'taxi', customerPaysDriver: true }
      const closed = menu({ status: 'closed', date: '2026-12-09' })
      await openApp(page, width, { ...cook, '/api/cook/today': today({ date: '2026-12-09', menu: closed, orders: 2, total: 120000, pickupOrders: 1, taxiOrders: 1 }), '/api/cook/menus/5': closed, '/api/cook/menus/5/orders': { orders: [order, taxi], dishes: [{ menuItemId: 11, name: 'Plov', qty: 4 }], addresses: [] } })
      await expect(page.getByText('Olib ketish: 1')).toBeVisible()
      await page.getByRole('navigation').getByRole('button', { name: 'Buyurtmalar', exact: true }).click()
      await expect(page.getByRole('button', { name: 'Tayyor', exact: true })).toBeVisible()
      await expect(page.getByText('Yetkazish: taksi')).toBeVisible()
      await expect(page.getByText('status_', { exact: false })).toHaveCount(0)
      await expectLayout(page, 'Buyurtmalar: olib ketish va taksi')
      await shoot(page, width, 'K3-cook-orders-pickup-taxi')
    })

    test('customer: the menu terms card (C1) and the cart by distance (C2)', async ({ page }) => {
      await openCustomer(page, width)
      await expect(page.getByRole('region', { name: 'Yetkazish shartlari' })).toBeVisible()
      await shoot(page, width, 'C1-customer-menu-terms')

      await toCart(page, 3)
      await expect(page.getByText("Yetkazish: 3,2 km · 16 400 so'm")).toBeVisible()
      await expect(page.getByText('Yana 2 porsiya — yetkazish bepul')).toBeVisible()
      await expectLayout(page, 'Savat: masofaga qarab')
      await shoot(page, width, 'C2-cart-distance')

      await page.getByRole('radiogroup', { name: 'Qanday olasiz?' }).locator('label').filter({ hasText: /^Olib ketish$/ }).click()
      await expect(page.getByText('Olib ketish: bepul')).toBeVisible()
      await expectLayout(page, 'Savat: olib ketish')
      await shoot(page, width, 'C4-cart-pickup')
    })

    test('customer: the cart by taxi (C3)', async ({ page }) => {
      await openCustomer(page, width, deliveryTerms({ mode: 'taxi', freeFromPortions: 5 }))
      await toCart(page, 1)
      await expect(page.getByText('Taksi narxi jami summaga kirmaydi.')).toBeVisible()
      await expectLayout(page, 'Savat: taksi')
      await shoot(page, width, 'C3-cart-taxi')
    })

    test('customer: past the radius (C5)', async ({ page }) => {
      await openCustomer(page, width, distance, 9)
      await toCart(page, 1)
      await expect(page.getByRole('alert')).toContainText('Yetkazib bera olmaymiz')
      await expect(page.getByRole('button', { name: 'Yetkazish mumkin emas' })).toBeDisabled()
      await expectLayout(page, 'Savat: radiusdan tashqarida')
      await shoot(page, width, 'C5-cart-outside-radius')
    })
  })
}
