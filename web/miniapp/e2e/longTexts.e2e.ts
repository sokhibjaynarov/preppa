import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { expectLayout } from './kit.ts'
import { openCourier, walks } from './screens.ts'
import type { Look } from './screens.ts'

// What people type can be one word as long as the field takes: a link, a row of letters. On every screen it wraps inside its
// card. Else one customer's address would push the buttons of the cook, who reads it, off the screen.

const width = 360
const longWord = 'm'.repeat(100)

/** The fields of the API's answers that hold what somebody typed. */
const typed = new Set([
  'name', 'displayName', 'firstName', 'customerName', 'cookName', 'courierName', 'contactName', 'addressName', 'title', 'text', 'description', 'addressText', 'entrance', 'floor',
  'apartment', 'landmark', 'note', 'comment', 'district', 'rejectReason', 'soldOutReason', 'bonuses', 'holder', 'cardHolder', 'bank', 'cardBank', 'cook', 'cooks',
])

function typedIn(value: unknown, isTyped = false): string[] {
  if (typeof value === 'string') return isTyped && value.length > 1 && !/^\d+$/.test(value) ? [value] : []
  if (Array.isArray(value)) return value.flatMap((item) => typedIn(item, isTyped))
  if (value === null || typeof value !== 'object') return []
  return Object.entries(value).flatMap(([key, item]) => typedIn(item, typed.has(key)))
}

/** Opens the screens and looks at each of them with everything somebody typed, as the API answered it, turned into long words. */
async function withLongWords(page: Page, open: (look: Look) => Promise<void>): Promise<void> {
  let found = 0
  const reading: Promise<string[]>[] = []
  page.on('response', (response) => {
    if (new URL(response.url()).pathname.startsWith('/api/')) reading.push(response.json().then((body: unknown) => typedIn(body), () => []))
  })
  await open(async (_, where) => {
    const texts = [...new Set((await Promise.all(reading)).flat())].sort((a, b) => b.length - a.length)
    // The whole page at once: nothing lies under the row of categories or the bar with the button, which stay when it scrolls.
    await page.setViewportSize({ width, height: 6000 })
    const { longer, outside, broken } = await page.evaluate(
      ([values, word]) => {
        const textNodes: Text[] = []
        const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
        while (walker.nextNode()) {
          const parent = walker.currentNode.parentElement!
          // The row of categories scrolls sideways on purpose; its names are the app's own.
          if (parent.checkVisibility() && !parent.closest('script, style, option, .sr-only, .overflow-x-auto')) textNodes.push(walker.currentNode as Text)
        }
        const nodes = textNodes.filter((node) => values.some((value) => node.data.includes(value))).map((node) => ({ node, text: node.data }))
        for (const { node } of nodes) for (const value of values) if (node.data.includes(value)) node.data = node.data.replaceAll(value, word)
        ;(window as unknown as { restoreTexts: () => void }).restoreTexts = () => nodes.forEach(({ node, text }) => (node.data = text))

        const range = document.createRange()
        const stickingOut = nodes.filter(({ node }) => {
          range.selectNodeContents(node)
          const { left, right } = range.getBoundingClientRect()
          const card = node.parentElement!.closest('section, form, li, fieldset, button')?.getBoundingClientRect()
          return left < -0.5 || right > Math.min(window.innerWidth, card?.right ?? window.innerWidth) + 0.5
        })
        // The app's own words, next to such a text, stay whole.
        const long = new Set(nodes.map(({ node }) => node))
        const broken: string[] = []
        for (const node of textNodes) {
          if (long.has(node)) continue
          for (const { 0: part, index } of node.data.matchAll(/[^\s\-–—/·]+/g)) {
            range.setStart(node, index)
            range.setEnd(node, index + part.length)
            if (new Set([...range.getClientRects()].map((rect) => Math.round(rect.top))).size > 1) broken.push(part)
          }
        }
        return { longer: nodes.length, outside: stickingOut.map(({ text }) => text), broken }
      },
      [texts, longWord] as const,
    )
    expect.soft(outside, `${where}: texts outside their card`).toEqual([])
    expect.soft(broken, `${where}: own words broken in two`).toEqual([])
    // A set only shows: no field and no button.
    if ((await page.locator('main :is(button, input, select, textarea)').count()) > 0) await expectLayout(page, where)
    await page.evaluate(() => (window as unknown as { restoreTexts: () => void }).restoreTexts())
    await page.setViewportSize({ width, height: 844 })
    found += longer
  })
  expect(found, 'texts made longer').toBeGreaterThan(0)
}

for (const [name, walk] of Object.entries(walks)) test(`long words, ${name}`, ({ page }) => withLongWords(page, (look) => walk(page, width, look)))

test("long words, the courier's page", ({ page }) =>
  withLongWords(page, async (look) => {
    await openCourier(page, width)
    await look(page, "the courier's page")
  }))
