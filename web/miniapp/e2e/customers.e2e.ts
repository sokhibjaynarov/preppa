import { expect, test } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { doneChecklist, today } from '../src/test/fixtures.ts'

// "Mijozlar" (the list with its totals and chips, and the customer card) at 390 and 360 px: long names, big sums and a long
// address wrap inside their rows; nothing sticks out of its card or overlaps, the page never scrolls sideways.

const row = (id: number, firstName: string, debt: number, addressName: string | null, orderCount: number, lastOrderDate: string | null) => ({
  id, userId: 100 + id, firstName, phone: '+998901234567', addressId: null, managedByCook: false, debt, ledgerBalance: -debt, canMessage: true,
  addressName, orderCount, lastOrderDate,
})

const customers = [
  row(1, 'Dilnoza Abdurahmonova-Karimova', 1_175_000, 'Kapitalbank bosh ofisi, 5-qavat', 114, '2026-11-27'),
  row(2, 'Jasur', 70_000, 'IT Park', 9, '2026-12-04'),
  row(3, 'Madina Yusupova', 0, 'Uy', 21, '2026-12-01'),
  row(4, 'Shahzod', 0, null, 0, null),
]

const card = {
  id: 1, firstName: 'Dilnoza Abdurahmonova-Karimova', phone: '+998901234567', managedByCook: false, canMessage: true,
  debt: 1_175_000, ledgerBalance: -1_175_000, addressName: 'Kapitalbank bosh ofisi, 5-qavat', orderCount: 114, lastOrderDate: '2026-11-27',
  unpaidOrders: [{ orderId: 91, menuId: 8, menuDate: '2026-11-25', total: 1_175_000, paid: 0, remaining: 1_175_000 }],
  payments: [{ id: 4, amount: 105_000, method: 'cash', note: 'Chek orqali, uzun izoh uzun izoh uzun izoh', createdAt: '2026-12-03T09:12:00Z' }],
  addresses: [],
}

const cook = {
  '/api/cook/today': today({ date: '2026-12-09', menu: null, orders: 0, total: 0 }),
  '/api/cook/start': doneChecklist,
  '/api/cook/customers': customers,
  '/api/cook/customers?sort=debt': customers,
  '/api/cook/customers/1/debt': card,
}

for (const width of WIDTHS) {
  test.describe(`customers ${width}px`, () => {
    test('the list, its chips and the customer card fit', async ({ page }) => {
      await openApp(page, width, cook)
      await page.getByRole('navigation').getByRole('button', { name: "Ko'proq", exact: true }).click()
      await page.getByText('Mijozlar', { exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Mijozlar' })).toBeVisible()
      await expect(page.getByText('Madina Yusupova')).toBeVisible()
      await expectLayout(page, 'Mijozlar')

      await page.getByRole('button', { name: "To'lanmagan 2", exact: true }).click()
      await expect(page.getByText('Madina Yusupova')).toBeHidden()
      await expectLayout(page, 'Mijozlar: faqat to\'lanmaganlar')

      await page.getByRole('button', { name: /Dilnoza/ }).click()
      await expect(page.getByRole('heading', { name: 'To\'lov qabul qilish' })).toBeVisible()
      await expectLayout(page, 'Mijoz kartasi')
    })
  })
}
