import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { openCourier, walks } from './screens.ts'
import { telegramThemes } from '../src/test/telegramThemes.ts'

// Contrast as the browser paints it (WCAG 2.1 AA) in every default Telegram theme: each text on a screen has 4.5:1 on what
// is really under it, each icon and each border of a field 3:1. telegram/theme.ts makes the colors; this looks for a
// component that puts one of them on a ground it was not made for. The themes change as they do in Telegram, by its event.

test.skip(({ browserName }) => browserName !== 'chromium', 'the colors are the same in every engine')
test.slow()

/** Everything on the screen that is too weak, in words. */
function weakSpots(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const canvas = document.createElement('canvas')
    canvas.width = 1
    canvas.height = 1
    const context = canvas.getContext('2d', { willReadFrequently: true })!
    /** The browser itself paints the layers one over another, so any CSS color will do. The last one may be faded. */
    const paint = (layers: string[], fade = 1) => {
      context.clearRect(0, 0, 1, 1)
      layers.forEach((layer, index) => {
        context.globalAlpha = index === layers.length - 1 ? fade : 1
        context.fillStyle = layer
        context.fillRect(0, 0, 1, 1)
      })
      context.globalAlpha = 1
      return context.getImageData(0, 0, 1, 1).data
    }
    const alpha = (color: string) => paint([color])[3]!
    const luminance = (color: Uint8ClampedArray) => {
      const [red, green, blue] = [...color.slice(0, 3)].map((channel) => channel / 255).map((value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4))
      return 0.2126 * red! + 0.7152 * green! + 0.0722 * blue! + 0.05
    }

    /** The backgrounds under an element from the first solid one up to its own; a gradient has a stack for each of its ends. */
    const grounds = (element: Element | null): string[][] => {
      let stacks: string[][] = [[]]
      for (let current = element; current; current = current.parentElement) {
        const { backgroundColor, backgroundImage } = getComputedStyle(current)
        const ends = backgroundImage.startsWith('linear-gradient') ? backgroundImage.match(/(?:rgba?|color|oklab|oklch|lab)\([^()]*\)/g) : null
        const layers = ends ?? (alpha(backgroundColor) > 0 ? [backgroundColor] : [])
        if (layers.length === 0) continue
        stacks = layers.flatMap((layer) => stacks.map((stack) => [layer, ...stack]))
        if (alpha(layers[0]!) === 255) return stacks
      }
      return stacks.map((stack) => ['Canvas', ...stack])
    }
    const contrast = (color: string, stacks: string[][], fade = 1) =>
      Math.min(
        ...stacks.map((stack) => {
          const [darker, lighter] = [luminance(paint([...stack, color], fade)), luminance(paint(stack))].sort((a, b) => a - b)
          return lighter! / darker!
        }),
      )

    const found = new Map<string, number>()
    const check = (what: string, element: Element, color: string, least: number, on = element) => {
      if (alpha(color) === 0) return
      let fade = 1
      for (let current: Element | null = element; current; current = current.parentElement) fade *= Number(getComputedStyle(current).opacity)
      const ratio = contrast(color, grounds(on), fade)
      // This canvas rounds every layer.
      if (ratio < least - 0.03) found.set(`${what} (${element.className.toString().slice(0, 60) || element.tagName})`, ratio)
    }
    const shown = (element: Element) =>
      element.checkVisibility({ visibilityProperty: true, opacityProperty: true }) && !element.closest(':disabled, [aria-disabled=true], option, .sr-only')

    const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    while (texts.nextNode()) {
      const text = texts.currentNode.textContent!.trim()
      const parent = texts.currentNode.parentElement!
      if (text && !parent.closest('script, style') && shown(parent)) check(`"${text.slice(0, 40)}"`, parent, getComputedStyle(parent).color, 4.5)
    }
    for (const icon of document.querySelectorAll('svg')) if (shown(icon)) check('an icon', icon, getComputedStyle(icon).color, 3)
    for (const field of document.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>('input, textarea, select')) {
      if (!shown(field) || field.matches('[type=checkbox], [type=radio], [type=file]')) continue
      if (field.value) check(`the value "${field.value.slice(0, 40)}"`, field, getComputedStyle(field).color, 4.5)
      else if (field.matches('[placeholder]')) check('a placeholder', field, getComputedStyle(field, '::placeholder').color, 4.5)
    }
    for (const box of document.querySelectorAll('[class*="border-tg-control"]')) {
      if (!shown(box)) continue
      check('a border, from inside', box, getComputedStyle(box).borderTopColor, 3)
      check('a border, from outside', box, getComputedStyle(box).borderTopColor, 3, box.parentElement!)
    }
    return [...found].map(([what, ratio]) => `${ratio.toFixed(2)}: ${what}`)
  })
}

async function expectReadable(page: Page, where: string): Promise<void> {
  const weak: string[] = []
  for (const [name, theme] of telegramThemes) {
    const color = await page.evaluate(async (params) => {
      const heard = new Promise((resolve) => window.addEventListener('message', resolve, { once: true }))
      window.postMessage(JSON.stringify({ eventType: 'theme_changed', eventData: { theme_params: params } }), '*')
      await heard
      return getComputedStyle(document.body).backgroundColor
    }, theme)
    expect(color, `${name} is on`).toBe(`rgb(${[1, 3, 5].map((start) => Number.parseInt(theme.bg_color!.slice(start, start + 2), 16)).join(', ')})`)
    weak.push(...(await weakSpots(page)).map((spot) => `${name}: ${spot}`))
  }
  expect(weak, where).toEqual([])
}

for (const [name, walk] of Object.entries(walks)) test(name, ({ page }) => walk(page, 390, expectReadable))

// The courier's page is outside Telegram, in the plain colors of the phone's light or dark mode.
for (const colorScheme of ['light', 'dark'] as const) {
  test(`the courier's page in the ${colorScheme} mode of the phone`, async ({ page }) => {
    await page.emulateMedia({ colorScheme })
    await openCourier(page, 390)
    // The map is a light picture in both modes: MapLibre writes its sources (they have to be readable) on half-transparent white.
    await page.evaluate(() => {
      const map = document.createElement('div')
      map.className = 'maplibregl-map'
      map.innerHTML = '<div style="background: rgb(255 255 255 / 0.5)">Data from OpenStreetMap</div>'
      document.querySelector('main')!.append(map)
    })
    expect(await weakSpots(page)).toEqual([])
    // The app's own blue, not the browser's link color (violet in Chrome's dark mode).
    await expect(page.getByRole('link', { name: /Google/ })).toHaveCSS('color', colorScheme === 'dark' ? 'rgb(127, 190, 245)' : 'rgb(25, 90, 143)')
  })
}
