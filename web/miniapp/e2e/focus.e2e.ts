import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { openApp } from './kit.ts'
import { customerMenu, customerOrder, itPark, me, menuDay, menuDays } from '../src/test/customerFixtures.ts'

// The focus in a real browser, by keyboard: a new screen starts at its heading, a question at its safe answer, and closing
// the question goes back to its button. The heading has no ring and moves nothing.

const order = customerOrder()
const customer = {
  '/api/customer/me': me(),
  '/api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', myOrderId: 40 })]),
  '/api/customer/menus/5': customerMenu({ myOrderId: 40 }),
  '/api/customer/addresses': [itPark],
  '/api/customer/orders': { orders: Array.from({ length: 12 }, (_, index) => ({ ...order, id: 40 + index })), nextBefore: null },
  '/api/customer/orders/40': order,
  '/api/customer/balance': { debt: 0, card: null },
}

async function press(page: Page, name: string | RegExp, key = 'Enter') {
  await page.getByRole('button', { name }).first().focus()
  await page.keyboard.press(key)
}

test('a new screen starts at its heading, without a ring and without a scroll', async ({ page }) => {
  await openApp(page, 360, customer, { roles: [], query: '&m=5' })
  await expect(page.getByRole('heading', { name: 'Plov' })).toBeVisible()
  await expect(page.locator('body')).toBeFocused()

  await press(page, 'Buyurtmalarim')
  const orders = page.getByRole('heading', { level: 1, name: 'Buyurtmalarim' })
  await expect(orders).toBeFocused()
  expect(await orders.evaluate((heading) => ({ ring: getComputedStyle(heading).outlineStyle, scrolled: window.scrollY }))).toEqual({ ring: 'none', scrolled: 0 })

  // From a long list scrolled down, the next screen is at its top as well, and Tab goes on from the heading.
  await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight))
  await press(page, 'Profil')
  await expect(page.getByRole('heading', { level: 1, name: 'Profil' })).toBeFocused()
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
  await page.keyboard.press('Tab')
  await expect(page.getByLabel('Ism')).toBeFocused()
})

test('a question opens on its safe answer and gives the focus back', async ({ page }) => {
  await openApp(page, 360, customer, { roles: [], query: '&m=5&page=orders' })
  await press(page, 'Buyurtmalarim')
  await press(page, /Plov × 2/)
  await expect(page.getByRole('heading', { level: 1, name: /40/ })).toBeFocused()

  await press(page, 'Buyurtmani bekor qilish')
  await expect(page.getByRole('button', { name: 'Bekor', exact: true })).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('button', { name: 'Buyurtmani bekor qilish' })).toBeFocused()
})
