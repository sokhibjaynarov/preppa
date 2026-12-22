import { expect, test } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { customerOrder, me, menuDays } from '../src/test/customerFixtures.ts'

// The customer's screens around the menu: what to do without one, and what is left to pay. The layout contract at 390 and
// 360 px, 44 px buttons, and the card number on one line.

const card = { number: '8600123456789012', holder: 'Malikaxon Abdurahmonova', bank: 'Uzcard' }

for (const width of WIDTHS) {
  test(`customer ${width}px: no menu yet, and the unpaid sum with the card`, async ({ page }) => {
    await openApp(
      page,
      width,
      {
        '/api/customer/me': me(),
        '/api/customer/menus/available': menuDays([]),
        '/api/customer/orders': { orders: [customerOrder({ status: 'delivered', editable: false })], nextBefore: null },
        '/api/customer/balance': { debt: 1_265_000, card },
      },
      { roles: [] },
    )
    const small = () => page.locator('main button:visible').evaluateAll((buttons) => buttons.filter((button) => button.getBoundingClientRect().height < 44).map((button) => button.textContent))

    await expect(page.getByText("Bugungi menyu yo'q")).toBeVisible()
    await expect(page.getByRole('button', { name: 'Barcha taomlar' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Botni ochish' })).toBeVisible()
    await expectLayout(page, 'no menu')
    expect(await small()).toEqual([])

    await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
    const unpaid = page.getByRole('region', { name: "To'lanmagan" })
    await expect(unpaid.getByText("1 265 000 so'm")).toBeVisible()
    const number = unpaid.getByText('Karta: 8600 1234 5678 9012')
    expect((await number.boundingBox())!.height, 'the card number is on one line').toBeLessThan(24)
    await expectLayout(page, 'the orders')
    expect(await small()).toEqual([])
  })
}
