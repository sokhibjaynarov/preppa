import { expect } from '@playwright/test'
import type { Page } from '@playwright/test'
import { mkdirSync } from 'node:fs'

// Shared by the e2e files: the Telegram launch (theme, init data) and the layout contract of a screen.

export const BOT = 8100000001
export const theme = { bg_color: '#ffffff', text_color: '#000000', hint_color: '#8e8e93', link_color: '#007aff', button_color: '#007aff', button_text_color: '#ffffff', secondary_bg_color: '#f2f2f7', header_bg_color: '#f8f8f8', section_bg_color: '#ffffff', destructive_text_color: '#ff3b30', bottom_bar_bg_color: '#f2f2f7' }

/** The URL hash Telegram opens the Mini App with (a fake signature: the API is mocked). */
export function launchHash(firstName = 'Malika', id = 7000000001): string {
  const user = encodeURIComponent(JSON.stringify({ id, first_name: firstName, language_code: 'uz' }))
  const initData = `user=${user}&chat_instance=1&chat_type=private&auth_date=${Math.floor(Date.now() / 1000)}&signature=abc&hash=${'a'.repeat(64)}`
  return `#tgWebAppData=${encodeURIComponent(initData)}&tgWebAppVersion=8.0&tgWebAppPlatform=ios&tgWebAppThemeParams=${encodeURIComponent(JSON.stringify(theme))}`
}

/** Inside Telegram: the SDK finds its bridge. */
export async function asTelegram(page: Page): Promise<void> {
  await page.addInitScript(() => {
    ;(window as unknown as { TelegramWebviewProxy: unknown }).TelegramWebviewProxy = { postEvent() {} }
  })
}

export type Box = { name: string; left: number; right: number; top: number; bottom: number }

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

export async function expectLayout(page: Page, where: string) {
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


const screens = process.env.SCREENS_DIR

/** The whole screen as the phone shows it scrolled through: the viewport grows to the page, so the tab bar sits at the end. */
export async function shot(page: Page, width: number, browserName: string, name: string) {
  if (!screens || width !== 390 || browserName !== 'webkit') return
  mkdirSync(screens, { recursive: true })
  const height = await page.evaluate(() => document.documentElement.scrollHeight)
  await page.setViewportSize({ width, height: Math.max(844, height) })
  await page.screenshot({ path: `${screens}/${name}.png` })
  await page.setViewportSize({ width, height: 844 })
}
