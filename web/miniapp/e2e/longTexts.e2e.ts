import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { expectLayout } from './kit.ts'
import { languages } from './languages.ts'
import type { Swap } from './languages.ts'
import { openCourier, walks } from './screens.ts'
import type { Look } from './screens.ts'

// What people type can be one word as long as the field takes: a link, a row of letters. On every screen it wraps inside its
// card. Else one customer's address would push the buttons of the cook, who reads it, off the screen.
//
// The app's own words are never cut in two for it ("O'zbekc/ha"), in none of the three languages: not next to such a text,
// and not with ordinary names on a phone of 320 px. And no text stands over another one.

const width = 360
const narrow = 320
const longWord = 'm'.repeat(100)

/**
 * The phone chooses the font: an iPhone's is wider than that of Windows, and on Samsung's and Xiaomi's phones people pick
 * their own. Android also makes every text larger as its settings say. So the screens are looked at in a wide font: Verdana
 * (Windows, macOS), DejaVu Sans (Linux, the CI). At 320 px that is as tight as a text 1.4 times as large at 360 px.
 */
const wideFont = ":root { --font-sans: Verdana, 'DejaVu Sans', sans-serif }"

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

/**
 * Writes the screen's texts in another language and, when there is a `word`, writes it for everything somebody typed (`values`).
 * Says which texts stick out of their card or button, which stand over another one, and which of the app's own words are cut
 * in two. `putBack` undoes it.
 */
const rewrite = (page: Page, swaps: Swap[], values: string[], word: string | null) =>
  page.evaluate(
    ([swaps, values, word]) => {
      const nodes: Text[] = []
      const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
      while (walker.nextNode()) {
        const parent = walker.currentNode.parentElement!
        // The row of categories scrolls sideways on purpose; its names are the app's own. What a text area holds has no place of its own.
        if (/\S/.test(walker.currentNode.textContent!) && parent.checkVisibility() && !parent.closest('script, style, option, textarea, .sr-only, .overflow-x-auto')) nodes.push(walker.currentNode as Text)
      }
      const before = nodes.map((node) => node.data)
      ;(window as unknown as { putBack: () => void }).putBack = () => nodes.forEach((node, index) => (node.data = before[index]!))

      const rules = swaps.map(({ from, to }) => ({ from: new RegExp(from), to }))
      for (const node of nodes) {
        const text = node.data.trim()
        for (const { from, to } of rules) {
          const found = from.exec(text)
          if (!found) continue
          node.data = to.replace(/\{(\w+)\}/g, (_, name: string) => found.groups?.[name] ?? '')
          break
        }
      }
      const long = new Set<Text>()
      for (const node of word === null ? [] : nodes) {
        for (const value of values) {
          if (!node.data.includes(value)) continue
          node.data = node.data.replaceAll(value, word!)
          long.add(node)
        }
      }

      const words = /[^\s\-–—/·]+/g
      const typed = new Set(values.flatMap((value) => value.match(words) ?? []))
      const range = document.createRange()
      const outside: string[] = []
      const cut: string[] = []
      const lines: { node: Text; line: DOMRect }[] = []
      for (const node of nodes) {
        range.selectNodeContents(node)
        const { left, right } = range.getBoundingClientRect()
        const box = node.parentElement!.closest('section, form, li, fieldset, button')?.getBoundingClientRect()
        if (left < Math.max(0, box?.left ?? 0) - 0.5 || right > Math.min(window.innerWidth, box?.right ?? window.innerWidth) + 0.5) outside.push(node.data)
        // A dish's description is cut after its second line on purpose: the rest is not seen.
        const end = node.parentElement!.closest('.line-clamp-2')?.getBoundingClientRect().bottom ?? Infinity
        lines.push(...[...range.getClientRects()].filter((line) => line.top < end - 3).map((line) => ({ node, line })))
        if (long.has(node)) continue
        for (const { 0: part, index } of node.data.matchAll(words)) {
          range.setStart(node, index)
          range.setEnd(node, index + part.length)
          if (!typed.has(part) && new Set([...range.getClientRects()].map((rect) => Math.round(rect.top))).size > 1) cut.push(part)
        }
      }
      // Two lines of one paragraph may touch: a line is a little taller than the room it takes.
      const meet = (a: DOMRect, b: DOMRect) => Math.min(a.right, b.right) - Math.max(a.left, b.left) > 3 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 3
      const over = lines.flatMap((a, index) => lines.slice(index + 1).filter((b) => a.node !== b.node && meet(a.line, b.line)).map((b) => `${a.node.data.trim()} / ${b.node.data.trim()}`))
      return { longer: long.size, outside, cut, over: [...new Set(over)], sideways: document.documentElement.scrollWidth - window.innerWidth }
    },
    [swaps, values, word] as const,
  )

const putBack = (page: Page) => page.evaluate(() => (window as unknown as { putBack: () => void }).putBack())

/** Opens the screens and looks at each of them, in every language: as it is, then with everything somebody typed, as the API answered it, as long words. */
async function withLongWords(page: Page, open: (look: Look) => Promise<void>): Promise<void> {
  let found = 0
  const reading: Promise<string[]>[] = []
  page.on('response', (response) => {
    if (new URL(response.url()).pathname.startsWith('/api/')) reading.push(response.json().then((body: unknown) => typedIn(body), () => []))
  })
  await open(async (_, where) => {
    await page.addStyleTag({ content: wideFont })
    const texts = [...new Set((await Promise.all(reading)).flat())].sort((a, b) => b.length - a.length)
    // A set only shows: no field and no button.
    const controls = (await page.locator('main :is(button, input, select, textarea)').count()) > 0
    for (const [language, swaps] of Object.entries(languages)) {
      for (const [size, word] of [[narrow, null], [width, null], [width, longWord]] as const) {
        const here = `${where}, ${language}, ${size} px${word ? ', long words' : ''}`
        // The whole page at once: nothing lies under the row of categories or the bar with the button, which stay when it scrolls.
        await page.setViewportSize({ width: size, height: 6000 })
        const { longer, outside, cut, over, sideways } = await rewrite(page, swaps, texts, word)
        expect.soft(outside, `${here}: texts outside their card or button`).toEqual([])
        expect.soft(cut, `${here}: own words cut in two`).toEqual([])
        expect.soft(over, `${here}: a text over another one`).toEqual([])
        expect.soft(sideways, `${here}: the page scrolls sideways`).toBeLessThanOrEqual(0)
        if (controls && word) await expectLayout(page, here)
        await putBack(page)
        found += longer
      }
    }
    await page.setViewportSize({ width, height: 844 })
  })
  expect(found, 'texts made longer').toBeGreaterThan(0)
}

for (const [name, walk] of Object.entries(walks)) test(`long words, ${name}`, ({ page }) => withLongWords(page, (look) => walk(page, width, look)))

test("long words, the courier's page", ({ page }) =>
  withLongWords(page, async (look) => {
    await openCourier(page, width)
    await look(page, "the courier's page")
  }))
