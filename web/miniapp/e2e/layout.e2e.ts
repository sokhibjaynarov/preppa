import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { doneChecklist, plov, salad, today } from '../src/test/fixtures.ts'
import { BOT, expectLayout, launchHash, shot } from './support.ts'

// The layout contract of the form screens, in a real browser at the two phone widths that matter (SPEC "Mini App"):
// no field sticks out of its card, no two fields overlap, the page never scrolls sideways. The reported bug: on iPhone
// the date and time inputs of "Yangi menyu" were wider than the card and the two time inputs overlapped.

const WIDTHS = [390, 360]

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
  creditAllowed: true,
  creditBlock: false,
  language: 'uz',
  notifyEachOrder: true,
  defaultDeliveryFee: 5000,
  defaultDeliveryFeeSet: true,
  debtRemindersEnabled: true,
  subscription: { status: 'trial', trialEndsAt: '2027-03-01T00:00:00Z', paidUntil: null },
}

const dishes = [
  plov,
  salad,
  { ...plov, id: 3, name: 'Juda uzun nomli taom: qo‘y go‘shtli qozon kabob kartoshka bilan', category: 'second_course', price: 125000, photoUrl: null },
]

const groups = [
  { id: 1, chatId: -1001, title: 'IT Park 3-qavat buyurtmalari', memberCount: 40, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [] },
]

const responses: Record<string, unknown> = {
  '/api/cook/today': today({ date: '2026-12-07' }),
  '/api/cook/start': doneChecklist,
  '/api/cook/dishes': dishes,
  '/api/cook/menus': [],
  '/api/cook/settings': settings,
  '/api/cook/groups': groups,
  '/api/cook/addresses': [],
  '/api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_x' },
}

async function openCook(page: Page, width: number, overrides: Record<string, unknown> = {}) {
  await page.setViewportSize({ width, height: 844 })
  await page.addInitScript(() => {
    ;(window as unknown as { TelegramWebviewProxy: unknown }).TelegramWebviewProxy = { postEvent() {} }
  })
  await page.route('**/api/**', async (route) => {
    const url = new URL(route.request().url())
    if (url.pathname === '/api/auth/miniapp') {
      return route.fulfill({ json: { token: 'e2e', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 1, roles: ['cook'] } })
    }
    if (route.request().method() !== 'GET') return route.fulfill({ status: 400, json: { code: 'e2e_readonly' } })
    return route.fulfill({ json: { ...responses, ...overrides }[url.pathname] ?? [] })
  })
  await page.goto(`/?b=${BOT}${launchHash()}`)
  await expect(page.getByRole('heading', { name: 'Bugun' })).toBeVisible()
}

for (const width of WIDTHS) {
  test.describe(`${width}px`, () => {
    test('Yangi menyu: date and the two time inputs fit the card and do not overlap', async ({ page }) => {
      // No default delivery times saved yet: the two delivery inputs start empty.
      await openCook(page, width, { '/api/cook/settings': { ...settings, defaultDeliveryFrom: null, defaultDeliveryTo: null } })
      await page.getByRole('navigation').getByRole('button', { name: 'Menyu', exact: true }).click()
      await page.getByRole('button', { name: 'Yangi menyu' }).first().click()
      await expect(page.getByRole('heading', { name: 'Yangi menyu' })).toBeVisible()

      // Empty time inputs show a placeholder instead of nothing (iOS draws an empty native input blank).
      await expect(page.getByText('--:--').first()).toBeVisible()
      await expectLayout(page, 'Yangi menyu')

      // The two delivery times sit side by side in one row, equal width, inside the card.
      const from = await page.getByLabel('Yetkazish boshlanishi').evaluate((e) => (e.parentElement as HTMLElement).getBoundingClientRect().toJSON())
      const to = await page.getByLabel('Yetkazish tugashi').evaluate((e) => (e.parentElement as HTMLElement).getBoundingClientRect().toJSON())
      expect(Math.abs(from.width - to.width)).toBeLessThanOrEqual(1)
      expect(from.right).toBeLessThanOrEqual(to.left)
      expect(Math.abs(from.top - to.top)).toBeLessThanOrEqual(1)
    })

    test('the date reads day.month.year in Uzbek whatever the device region is', async ({ page }) => {
      await openCook(page, width)
      await page.getByRole('navigation').getByRole('button', { name: 'Menyu', exact: true }).click()
      await page.getByRole('button', { name: 'Yangi menyu' }).first().click()
      const input = page.locator('input[type=date]').first()
      await input.fill('2026-12-08')
      await expect(page.getByText('08.12.2026')).toBeVisible()
      await expect(page.getByText(/Dec/)).toHaveCount(0)
      expect(await input.getAttribute('lang')).toBe('uz')
    })

    test('Menyu (empty): both buttons are full width, stacked, the same height', async ({ page }) => {
      await openCook(page, width)
      await page.getByRole('navigation').getByRole('button', { name: 'Menyu', exact: true }).click()
      const copy = page.getByRole('button', { name: 'Oxirgi menyuni nusxalash' })
      const fresh = page.getByRole('button', { name: 'Yangi menyu' }).last()
      await expect(copy).toBeVisible()
      const a = await copy.boundingBox()
      const b = await fresh.boundingBox()
      expect(a && b && Math.abs(a.width - b.width) <= 1 && Math.abs(a.x - b.x) <= 1 && b.y >= a.y + a.height).toBe(true)
      expect(a!.height).toBeGreaterThanOrEqual(44)
      expect(b!.height).toBeGreaterThanOrEqual(44)
      await expectLayout(page, 'Menyu')
    })

    test('Sozlamalar: the seven work-day chips are one row, the time pair and inputs fit', async ({ page }) => {
      await openCook(page, width)
      await page.getByRole('navigation').getByRole('button', { name: "Ko'proq", exact: true }).click()
      await page.getByText('Sozlamalar', { exact: true }).click()
      await expect(page.getByRole('heading', { name: 'Sozlamalar' })).toBeVisible()
      await expect(page.getByLabel('Karta raqami')).toHaveValue('8600 1234 5678 9012')
      await expect(page.getByLabel('Bank (ixtiyoriy)')).toHaveValue('Uzcard')
      await expectLayout(page, 'Sozlamalar')
      await shot(page, width, test.info().project.name, '08-oshpaz-sozlamalar-karta')
      // No tab bar on a form screen: the save button is the only thing fixed at the bottom.
      await expect(page.getByRole('navigation')).toHaveCount(0)

      const chips = page.getByRole('group', { name: /Ish kunlari/ }).locator('label')
      await expect(chips).toHaveCount(7)
      const boxes = await chips.evaluateAll((els) => els.map((e) => e.getBoundingClientRect().toJSON()))
      expect(new Set(boxes.map((box) => Math.round(box.top))).size).toBe(1)
      expect(new Set(boxes.map((box) => Math.round(box.width))).size).toBeLessThanOrEqual(2) // equal up to a rounding pixel
      for (const box of boxes) expect(box.height).toBeGreaterThanOrEqual(44)
    })

    test('Yangi taom: fields and the photo picker fit', async ({ page }) => {
      await openCook(page, width)
      await page.getByRole('navigation').getByRole('button', { name: 'Taomlar', exact: true }).click()
      await page.getByRole('button', { name: "Taom qo'shish" }).first().click()
      await expect(page.getByRole('heading', { name: 'Yangi taom' })).toBeVisible()
      await expect(page.getByText("Rasm qo'shish")).toBeVisible()
      await expectLayout(page, 'Yangi taom')
    })

    test('Taomlar list: rows fit', async ({ page }) => {
      await openCook(page, width)
      await page.getByRole('navigation').getByRole('button', { name: 'Taomlar', exact: true }).click()
      await expect(page.getByRole('button', { name: /Salat/ })).toBeVisible()
      await expectLayout(page, 'Taomlar')
    })
  })
}
