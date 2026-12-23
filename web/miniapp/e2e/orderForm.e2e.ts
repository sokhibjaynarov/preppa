import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { cookTerms, dishRow, doneChecklist, menu, setRow, today } from '../src/test/fixtures.ts'

// The cook's phone order and the payment form at 390 and 360 px, with long names and addresses: every problem under its
// field, the small forms for a new customer and a new address, what the order costs, the question before a refund, and
// what a courier's cash and a waiting receipt say over the payment. Nothing sticks out of its card or overlaps, no screen
// scrolls sideways.

const blank = { addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null }
const open = menu({
  date: '2026-12-09',
  deadlineAt: '2099-12-09T06:00:00Z',
  status: 'open',
  items: [
    dishRow({ id: 11, dishId: 1, name: "Toshkent to'y oshi, qazi va bedana tuxumi bilan" }),
    dishRow({ id: 12, dishId: 2, name: 'Salat', category: 'salad', price: 12_000, soldOut: true }),
    setRow(),
  ],
})
const customers = [
  { id: 21, userId: 1, firstName: 'Dilnoza', phone: '+998901112233', addressId: 3, managedByCook: false },
  { id: 22, userId: 2, firstName: 'Abdurahmon Abdurahmonovich Karimov', phone: '+998902223344', addressId: null, managedByCook: true },
]
const order = {
  id: 31, menuId: 5, customerId: 21, customerName: 'Dilnoza', customerPhone: '+998901112233', addressId: 3, addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, ...blank },
  status: 'accepted', items: [{ menuItemId: 11, name: 'Osh', qty: 3, unitPrice: 30_000, lineTotal: 90_000 }], subtotal: 90_000, deliveryFee: 5_000, discount: 0, total: 95_000,
  paymentMethod: 'card', paidStatus: 'unpaid', comment: null, createdAt: '2026-12-09T04:00:00Z', paid: 0, receiptPaid: 95_000, receipt: 'confirmed',
  fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null, version: 'v1',
}
const cook: Record<string, unknown> = {
  '/api/cook/today': today({ date: '2026-12-09', menu: open, orders: 1, total: 95_000 }),
  '/api/cook/start': doneChecklist,
  '/api/cook/menus/5': open,
  '/api/cook/menus/5/orders': { orders: [order], dishes: [], addresses: [] },
  '/api/cook/customers': customers,
  '/api/cook/addresses': [{ id: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, ...blank, contactName: null, contactPhone: null, active: true }],
  '/api/cook/customers/22/addresses': [
    { id: 40, cookCustomerId: 22, name: 'Uy', lat: null, lng: null, ...blank, addressText: "Chilonzor tumani, 9-mavze, 14-uy, uchinchi podyezd, domofon ishlamaydi", active: true },
  ],
  '/api/cook/delivery': cookTerms({ mode: 'distance', baseFee: 10_000, perKmFee: 2_000, kitchen: { lat: 41.3111, lng: 69.2797 }, pickup: { enabled: true, text: "Amir Temur ko'chasi, 12-uy", landmark: null, note: null, point: { lat: 41.3111, lng: 69.2797 } } }),
}

const card = {
  id: 1, firstName: 'Dilnoza Abdurahmonova-Karimova', phone: '+998901234567', managedByCook: false, canMessage: true, debt: 1_175_000, ledgerBalance: -1_175_000,
  addressName: 'IT Park', orderCount: 114, lastOrderDate: '2026-11-27', payments: [], addresses: [],
  unpaidOrders: [{ orderId: 91, menuId: 8, menuDate: '2026-11-25', total: 1_175_000, paid: 0, remaining: 1_175_000 }],
  pendingCourierCash: 1_105_000,
  pendingCourierMenus: [{ menuId: 7, menuDate: '2026-11-24', amount: 70_000 }, { menuId: 8, menuDate: '2026-11-25', amount: 1_035_000 }],
  pendingReceipts: [{ orderId: 90, menuId: 8, menuDate: '2026-11-25', remaining: 1_175_000 }, { orderId: 95, menuId: 9, menuDate: '2026-12-09', remaining: 95_000 }],
}

/** "Buyurtmani saqlash" is Telegram's own button here: press it the way Telegram does. */
const save = (page: Page) => page.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'main_button_pressed', eventData: {} }), '*'))

for (const width of WIDTHS) {
  test.describe(`phone order ${width}px`, () => {
    test('a new order: the problems, the small forms and the sum', async ({ page }) => {
      await openApp(page, width, cook)
      await page.getByRole('navigation').getByRole('button', { name: 'Buyurtmalar', exact: true }).click()
      await page.getByRole('button', { name: "Buyurtma qo'shish" }).click()
      const customer = page.getByLabel('Mijoz', { exact: true })
      await expect(customer).toBeVisible()
      await expectLayout(page, 'Yangi buyurtma')

      await save(page)
      await expect(customer).toBeFocused()
      await expect(page.getByText('Kamida bitta taom sonini kiriting')).toBeVisible()
      await expectLayout(page, 'Yangi buyurtma: xatolar')

      await page.getByRole('button', { name: 'Yangi mijoz' }).click()
      await expect(page.getByLabel('Ism')).toBeFocused()
      await page.getByRole('button', { name: "Mijozni qo'shish" }).click()
      await expectLayout(page, 'Yangi mijoz')

      await customer.selectOption('22')
      await page.getByRole('button', { name: "Mijozga manzil qo'shish" }).click()
      await page.getByRole('button', { name: 'Manzilni saqlash' }).click()
      await expectLayout(page, 'Mijozning yangi manzili')

      await page.getByLabel('Manzil', { exact: true }).selectOption('40')
      await page.getByLabel(/^Toshkent to'y oshi/).fill('2')
      await expect(page.getByText(/^Jami:/)).toHaveCount(0)
      await page.getByLabel("Yetkazish narxi (so'm)").fill('15.000')
      await expect(page.getByText("Jami: 75 000 so'm")).toBeVisible()
      await expectLayout(page, 'Yangi buyurtma: jami')
    })

    test('an order made smaller after its receipt was confirmed: the question, its safe answer first', async ({ page }) => {
      await openApp(page, width, cook)
      await page.getByRole('navigation').getByRole('button', { name: 'Buyurtmalar', exact: true }).click()
      await page.getByRole('button', { name: /Dilnoza/ }).click()
      await page.getByLabel(/^Toshkent to'y oshi/).fill('1')
      await save(page)

      await expect(page.getByRole('button', { name: "Yo'q" })).toBeFocused()
      await expect(page.getByRole('button', { name: 'Ha, saqlash' })).toBeVisible()
      await expectLayout(page, "Mijozga qaytariladigan pul: savol")
    })

    test("a courier's cash and card receipts that wait, over the payment form", async ({ page }) => {
      await openApp(page, width, { ...cook, '/api/cook/customers?sort=debt': [{ ...card, userId: 1, addressId: 3 }], '/api/cook/customers/1/debt': card })
      await page.getByRole('navigation').getByRole('button', { name: "Ko'proq", exact: true }).click()
      await page.getByText('Mijozlar', { exact: true }).click()
      await page.getByRole('button', { name: /Dilnoza/ }).click()

      const [cash, receipts] = [page.getByRole('note').first(), page.getByRole('note').last()]
      await expect(cash).toContainText("1 105 000 so'm naqd olgan")
      await expect(cash.getByRole('button')).toHaveCount(2)
      await expect(receipts.getByRole('button')).toHaveText(["Chek · 25-noy · 1 175 000 so'm", "Chek · 9-dek · 95 000 so'm"])
      await expectLayout(page, "To'lov: kuryer olgan naqd va cheklar")
    })
  })
}
