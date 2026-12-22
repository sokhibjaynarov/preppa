import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { doneChecklist, today } from '../src/test/fixtures.ts'

// SPEC "Qabul mezonlari": on "Mijozlar" (the list and the customer card) and on "Hisobotlar" every control (button, chip,
// row, field) is at least 44 px high at 390 and 360 px, and the reports never scroll sideways.

const customer = (id: number, firstName: string, debt: number) => ({
  id, userId: 100 + id, firstName, phone: '+998901234567', addressId: null, managedByCook: false, debt, ledgerBalance: -debt, canMessage: true,
  addressName: 'IT Park', orderCount: 9, lastOrderDate: '2026-12-04',
})
const customers = [customer(1, 'Dilnoza Abdurahmonova-Karimova', 1_175_000), customer(2, 'Jasur', 0)]
const card = {
  id: 1, firstName: 'Dilnoza', phone: '+998901234567', managedByCook: false, canMessage: true, debt: 1_175_000, ledgerBalance: -1_175_000,
  addressName: 'IT Park', orderCount: 114, lastOrderDate: '2026-11-27',
  unpaidOrders: [{ orderId: 91, menuId: 8, menuDate: '2026-11-25', total: 1_175_000, paid: 0, remaining: 1_175_000 }],
  payments: [{ id: 4, amount: 105_000, method: 'cash', note: 'Chek orqali', createdAt: '2026-12-03T09:12:00Z' }],
  addresses: [],
}
const bucket = (day: number, sales: number) => ({ start: `2026-12-0${day}`, end: `2026-12-0${day}`, orders: 3, sales, received: sales, refunded: 0, net: sales })
const report = (granularity: string) => ({
  granularity, today: '2026-12-05', buckets: [bucket(3, 60_000), bucket(4, 70_000), bucket(5, 90_000)], selected: bucket(5, 90_000), averageCheck: 30_000,
  dishes: [{ dishId: 1, name: "Qo'y go'shtidan tayyorlangan to'y oshi", qty: 125, total: 3_750_000 }],
  addresses: [{ addressId: 3, name: 'Kapitalbank bosh ofisi, 5-qavat', personal: false, orders: 30, total: 1_900_000 }],
  unpaid: { total: 1_175_000, ledgerDebt: 1_175_000, customers: 1 },
})
const cook = {
  '/api/cook/today': today({ date: '2026-12-05', menu: null, orders: 0, total: 0 }),
  '/api/cook/start': doneChecklist,
  '/api/cook/customers': customers,
  '/api/cook/customers?sort=debt': customers,
  '/api/cook/customers/1/debt': card,
  '/api/cook/reports?granularity=day': report('day'),
  '/api/cook/reports?granularity=week': report('week'),
  '/api/cook/reports?granularity=month': report('month'),
}

/** Every control of the screen (a radio or checkbox is tapped on its label) with its height. */
async function expectTouchTargets(page: Page, where: string) {
  const heights = await page.evaluate(() =>
    [...document.querySelectorAll('main :is(button, a[href], input, select, textarea, summary, [role=button], [role=radio])')]
      .map((element) => (element.matches('input[type=radio], input[type=checkbox]') ? (element.closest('label') ?? element) : element))
      .filter((element) => {
        const box = element.getBoundingClientRect()
        const style = getComputedStyle(element)
        return box.width > 1 && box.height > 1 && style.visibility !== 'hidden' && style.display !== 'none'
      })
      .map((element) => ({
        name: `${element.tagName.toLowerCase()} "${(element.getAttribute('aria-label') || element.textContent || '').trim().replace(/\s+/g, ' ').slice(0, 40)}"`,
        height: Math.round(element.getBoundingClientRect().height * 10) / 10,
      })),
  )
  expect(heights.length, `${where}: found controls`).toBeGreaterThan(0)
  expect(heights.filter((control) => control.height < 43.5), `${where}: controls lower than 44 px`).toEqual([])
}

const more = async (page: Page, name: string) => {
  await page.getByRole('navigation').getByRole('button', { name: "Ko'proq", exact: true }).click()
  await page.getByText(name, { exact: true }).click()
}

for (const width of WIDTHS) {
  test.describe(`touch targets ${width}px`, () => {
    test('the customers list and card', async ({ page }) => {
      await openApp(page, width, cook)
      await more(page, 'Mijozlar')
      await expect(page.getByText('Jasur')).toBeVisible()
      await expectTouchTargets(page, 'Mijozlar')

      await page.getByRole('button', { name: /Dilnoza/ }).click()
      await expect(page.getByRole('heading', { name: "To'lov qabul qilish" })).toBeVisible()
      await expectTouchTargets(page, 'Mijoz kartasi')
    })

    test('the reports: day, week and month', async ({ page }) => {
      await openApp(page, width, cook)
      await more(page, 'Hisobotlar')
      for (const period of ['Kun', 'Hafta', 'Oy']) {
        await page.getByRole('radio', { name: period, exact: true }).check({ force: true })
        await expect(page.getByRole('radio', { name: period, exact: true })).toBeChecked()
        await expect(page.getByRole('list', { name: 'Davrlar' })).toBeVisible()
        await expectLayout(page, `Hisobotlar: ${period}`)
        await expectTouchTargets(page, `Hisobotlar: ${period}`)
      }
    })
  })
}
