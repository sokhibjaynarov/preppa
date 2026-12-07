import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { doneChecklist, plov, salad, today } from '../src/test/fixtures.ts'

// The layout contract of the form screens, in a real browser at the two phone widths that matter (SPEC "Mini App"):
// no field sticks out of its card, no two fields overlap, the page never scrolls sideways. The reported bug: on iPhone
// the date and time inputs of "Yangi menyu" were wider than the card and the two time inputs overlapped.

const WIDTHS = [390, 360]
const BOT = 8100000001
const theme = { bg_color: '#ffffff', text_color: '#000000', hint_color: '#8e8e93', link_color: '#007aff', button_color: '#007aff', button_text_color: '#ffffff', secondary_bg_color: '#f2f2f7', header_bg_color: '#f8f8f8', section_bg_color: '#ffffff', destructive_text_color: '#ff3b30', bottom_bar_bg_color: '#f2f2f7' }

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
  const user = encodeURIComponent(JSON.stringify({ id: 7000000001, first_name: 'Malika', language_code: 'uz' }))
  const initData = `user=${user}&chat_instance=1&chat_type=private&auth_date=${Math.floor(Date.now() / 1000)}&signature=abc&hash=${'a'.repeat(64)}`
  const hash = `#tgWebAppData=${encodeURIComponent(initData)}&tgWebAppVersion=8.0&tgWebAppPlatform=ios&tgWebAppThemeParams=${encodeURIComponent(JSON.stringify(theme))}`
  await page.goto(`/?b=${BOT}${hash}`)
  await expect(page.getByRole('heading', { name: 'Bugun' })).toBeVisible()
}

type Box = { name: string; left: number; right: number; top: number; bottom: number }

/** Every field and button of the screen with its box, the box of the card it sits in, and the page's scroll width. */
async function measure(page: Page) {
  return page.evaluate(() => {
    const visible = (e: Element) => {
      const r = e.getBoundingClientRect()
      const s = getComputedStyle(e)
      return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none'
    }
    const box = (e: Element) => {
      const r = e.getBoundingClientRect()
      return { left: r.left, right: r.right, top: r.top, bottom: r.bottom }
    }
    const name = (e: Element) => `${e.tagName.toLowerCase()}${(e as HTMLInputElement).type ? `[${(e as HTMLInputElement).type}]` : ''} "${(e.getAttribute('aria-label') || e.textContent || (e as HTMLInputElement).placeholder || '').trim().replace(/\s+/g, ' ').slice(0, 30)}"`
    // A native date/time input is drawn by its box (the input itself is an invisible overlay); a checkbox by its label.
    const drawn = (e: Element) => (e.matches('input[type=date],input[type=time]') ? (e.parentElement as Element) : e.matches('input[type=checkbox],input[type=radio]') ? (e.closest('label') ?? e) : e)
    const fields = [...document.querySelectorAll('main input:not(.sr-only), main select, main textarea, main button')].filter(visible)
    const items = fields.map((e) => {
      const card = e.closest('section, form, li, fieldset')
      return { name: name(e), ...box(drawn(e)), card: card ? box(card) : null, link: /(^|\s)-mx-1(\s|$)/.test(e.className) }
    })
    return { items, scrollWidth: document.documentElement.scrollWidth, innerWidth: window.innerWidth }
  })
}

async function expectLayout(page: Page, where: string) {
  const { items, scrollWidth, innerWidth } = await measure(page)
  expect(items.length, `${where}: found fields`).toBeGreaterThan(0)
  expect(scrollWidth, `${where}: page scrolls sideways`).toBeLessThanOrEqual(innerWidth)
  const problems: string[] = []
  for (const item of items) {
    if (item.right > innerWidth + 0.5 || item.left < -0.5) problems.push(`${item.name} is outside the screen [${Math.round(item.left)}..${Math.round(item.right)}]`)
    // A text link keeps its 44 px tap area 4 px wider than its text on purpose (`-mx-1`).
    if (item.card && !item.link && (item.right > item.card.right + 0.5 || item.left < item.card.left - 0.5)) {
      problems.push(`${item.name} sticks out of its card [${Math.round(item.left)}..${Math.round(item.right)}] vs [${Math.round(item.card.left)}..${Math.round(item.card.right)}]`)
    }
  }
  const overlap = (a: Box, b: Box) => Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 1
  for (let i = 0; i < items.length; i++) {
    for (let j = i + 1; j < items.length; j++) {
      const a = items[i]!
      const b = items[j]!
      // Containment (a label around its checkbox) is not an overlap of two fields.
      const nested = (x: Box, y: Box) => x.left <= y.left && x.right >= y.right && x.top <= y.top && x.bottom >= y.bottom
      if (overlap(a, b) && !nested(a, b) && !nested(b, a)) problems.push(`${a.name} overlaps ${b.name}`)
    }
  }
  expect(problems, `${where}\n${problems.join('\n')}`).toEqual([])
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
      await expectLayout(page, 'Sozlamalar')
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
