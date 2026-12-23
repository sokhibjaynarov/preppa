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
  { ...row(5, 'Gulnora Rahmatullayeva-Yusupova', 0, 'Kapitalbank bosh ofisi, 5-qavat', 3, '2026-12-09'), waitingOrders: 1 },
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
      await expect(page.getByRole('button', { name: /Gulnora/ })).toContainText('Menyu hali ochiq')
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

// The card's "Aloqa" rows: a long address name (up to 100 characters) wraps on the right; the "Manzil" label stays on one
// line instead of being squeezed into one letter per line.
const longAddress = "Kapitalbank bosh ofisi binosi, 5-qavat, chap qanot, buxgalteriya bo'limi yonidagi xona, kirish 3"

for (const width of WIDTHS) {
  test.describe(`customer card contact ${width}px`, () => {
    test('a long address does not squeeze the address label', async ({ page }) => {
      await openApp(page, width, { ...cook, '/api/cook/customers/1/debt': { ...card, addressName: longAddress } })
      await page.getByRole('navigation').getByRole('button', { name: "Ko'proq", exact: true }).click()
      await page.getByText('Mijozlar', { exact: true }).click()
      await page.getByRole('button', { name: /Dilnoza/ }).click()
      const contact = page.getByRole('list', { name: 'Aloqa' })
      const label = contact.getByText('Manzil', { exact: true })
      await expect(label).toBeVisible()
      const [labelBox, phoneBox] = await Promise.all([label.boundingBox(), contact.getByText('Telefon', { exact: true }).boundingBox()])
      expect(labelBox!.height, 'the address label is one line, like the phone label').toBeLessThanOrEqual(phoneBox!.height + 1)
    })
  })
}
