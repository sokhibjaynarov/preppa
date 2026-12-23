import { expect } from '@playwright/test'
import type { Page } from '@playwright/test'

// Shared by the layout e2e files: a mocked Mini App session (no backend) and the layout contract check.

export const WIDTHS = [390, 360]
const BOT = 8100000001
const theme = { bg_color: '#ffffff', text_color: '#000000', hint_color: '#8e8e93', link_color: '#007aff', button_color: '#007aff', button_text_color: '#ffffff', secondary_bg_color: '#f2f2f7', header_bg_color: '#f8f8f8', section_bg_color: '#ffffff', destructive_text_color: '#ff3b30', bottom_bar_bg_color: '#f2f2f7' }

type Responses = Record<string, unknown>

/**
 * Opens the Mini App as a cook (or, with `roles: []`, a customer) with every GET answered from `responses` by path
 * (a function gets the URL), every write refused unless `writes` answers it.
 */
export async function openApp(
  page: Page,
  width: number,
  responses: Responses,
  options: { roles?: string[]; query?: string; writes?: Responses } = {},
) {
  await page.setViewportSize({ width, height: 844 })
  await page.addInitScript(() => {
    const native = window as unknown as { TelegramWebviewProxy: unknown; mainButton: unknown }
    native.TelegramWebviewProxy = {
      postEvent(type: string, data: string) {
        if (type === 'web_app_setup_main_button') native.mainButton = JSON.parse(data)
      },
    }
  })
  await page.route('**/api/**', async (route) => {
    const url = new URL(route.request().url())
    const method = route.request().method()
    if (url.pathname === '/api/auth/miniapp') {
      return route.fulfill({ json: { token: 'e2e', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 1, roles: options.roles ?? ['cook'] } })
    }
    if (method !== 'GET') {
      const write = options.writes?.[`${method} ${url.pathname}`]
      return write === undefined ? route.fulfill({ status: 400, json: { code: 'e2e_readonly' } }) : route.fulfill({ json: write })
    }
    const answer = responses[url.pathname + url.search] ?? responses[url.pathname]
    return route.fulfill({ json: answer ?? [] })
  })
  const user = encodeURIComponent(JSON.stringify({ id: 7000000001, first_name: 'Malika', language_code: 'uz' }))
  const initData = `user=${user}&chat_instance=1&chat_type=private&auth_date=${Math.floor(Date.now() / 1000)}&signature=abc&hash=${'a'.repeat(64)}`
  const hash = `#tgWebAppData=${encodeURIComponent(initData)}&tgWebAppVersion=8.0&tgWebAppPlatform=ios&tgWebAppThemeParams=${encodeURIComponent(JSON.stringify(theme))}`
  await page.goto(`/?b=${BOT}${options.query ?? ''}${hash}`)
}

/**
 * Telegram's own button at the bottom, pressed the way Telegram does it, once it says `label`: before that nobody can
 * press it and nobody listens (the cart has no button until the address list is there).
 */
export async function pressMainButton(page: Page, label: string) {
  await page.waitForFunction((text) => {
    const { mainButton } = window as unknown as { mainButton?: { text?: string; is_visible?: boolean; is_active?: boolean } }
    return mainButton?.is_visible && mainButton.is_active && mainButton.text?.startsWith(text)
  }, label)
  await page.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'main_button_pressed', eventData: {} }), '*'))
}

/**
 * The customer's profile with its addresses there. A press takes a moment between down and up: a list that comes in
 * between moves the buttons under it away, and none is pressed.
 */
export async function openProfile(page: Page) {
  await page.getByRole('button', { name: 'Profil' }).click()
  const addresses = page.getByRole('region', { name: 'Manzillarim' })
  await expect(addresses).toBeVisible()
  await expect(addresses.getByText('Yuklanmoqda…')).toHaveCount(0)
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
      return { name: name(e), ...box(drawn(e)), card: card ? box(card) : null, link: /(^|\s)-mx-1(\s|$)/.test(e.className), scrolls: e.closest('.overflow-x-auto') !== null }
    })
    return { items, scrollWidth: document.documentElement.scrollWidth, innerWidth: window.innerWidth }
  })
}

export async function expectLayout(page: Page, where: string) {
  const { items, scrollWidth, innerWidth } = await measure(page)
  expect(items.length, `${where}: found fields`).toBeGreaterThan(0)
  expect(scrollWidth, `${where}: page scrolls sideways`).toBeLessThanOrEqual(innerWidth)
  const problems: string[] = []
  for (const item of items) {
    // A row of days or categories scrolls sideways on purpose.
    if (!item.scrolls && (item.right > innerWidth + 0.5 || item.left < -0.5)) problems.push(`${item.name} is outside the screen [${Math.round(item.left)}..${Math.round(item.right)}]`)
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

