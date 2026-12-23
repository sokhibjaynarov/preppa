import { expect, test } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { customerMenu, customerOrder, me, menuDay, menuDays } from '../src/test/customerFixtures.ts'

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

// A cook may have set the Mini App to full screen in BotFather. Telegram then covers the top of the page: the phone's status
// bar and its own buttons (59 + 46 px on an iPhone).
test('customer, full screen: the categories, the heading they lead to and a toast stay below what Telegram covers', async ({ page }) => {
  const covered = 105
  const categories = ['first_course', 'second_course', 'salad', 'drink'] as const
  const items = categories.flatMap((category, row) =>
    [1, 2, 3, 4].map((n) => {
      const id = row * 10 + n
      return { id, dishId: id, name: `Taom ${id}`, description: null, category, photoUrl: null, price: 30000, remaining: null, soldOut: false }
    }))
  await openApp(
    page,
    390,
    {
      '/api/customer/me': me(),
      '/api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2099-12-05' })]),
      '/api/customer/menus/5': customerMenu({ date: '2099-12-05', items }),
      '/api/customer/orders': { orders: [], nextBefore: null },
    },
    { roles: [], writes: { 'PATCH /api/customer/profile': me() } },
  )
  const chips = page.getByRole('navigation', { name: 'Kategoriyalar' })
  await expect(chips).toBeVisible()
  await page.evaluate(() => {
    document.documentElement.style.setProperty('--tg-viewport-safe-area-inset-top', '59px')
    document.documentElement.style.setProperty('--tg-viewport-content-safe-area-inset-top', '46px')
  })

  await chips.getByRole('button', { name: 'Salat' }).click()
  const heading = page.getByRole('heading', { name: 'Salat' })
  await expect(heading).toBeInViewport()
  const below = async () => {
    const bar = (await chips.boundingBox())!
    return { bar: bar.y >= covered, heading: (await heading.boundingBox())!.y >= bar.y + bar.height }
  }
  await expect.poll(below).toEqual({ bar: true, heading: true })

  await page.getByRole('button', { name: 'Profil' }).click()
  await page.getByLabel('Ism').fill('Azizbek')
  await page.getByRole('button', { name: 'Saqlash' }).click()
  const toast = page.getByRole('status').filter({ hasText: 'Saqlandi' }).locator('p').first()
  await expect(toast).toBeVisible()
  expect((await toast.boundingBox())!.y).toBeGreaterThanOrEqual(covered)
})
