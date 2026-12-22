/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'
import { telegramTheme, telegramThemes } from '../test/telegramThemes.ts'
import { themeColors } from './theme.ts'
import type { TelegramTheme, ThemeColor, ThemeColors } from './theme.ts'

const components = import.meta.glob<string>(['/src/**/*.tsx', '/src/ui/*.ts', '!/src/**/*.test.*'], { query: '?raw', import: 'default', eager: true })
// Read from disk: Vitest serves CSS imports empty.
const css = readFileSync(`${process.cwd()}/src/index.css`, 'utf8')

type Rgb = [number, number, number]

function rgb(color: string): Rgb {
  return [1, 3, 5].map((start) => Number.parseInt(color.slice(start, start + 2), 16)) as Rgb
}

/** WCAG 2.1 contrast, 1 to 21. Written out here again on purpose: the test does not measure with the code it checks. */
function contrast(one: Rgb, other: Rgb): number {
  const [lighter, darker] = [one, other]
    .map((color) => color.map((channel) => channel / 255).map((value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4)))
    .map(([red, green, blue]) => 0.2126 * red! + 0.7152 * green! + 0.0722 * blue! + 0.05)
    .sort((a, b) => b - a)
  return lighter! / darker!
}

/** A ground is its layers from the bottom up, named as in the class names: `tg-section`, then `tg-danger/10` on it. */
type Ground = string[]

function paint(ground: Ground, colors: ThemeColors): Rgb {
  return ground.reduce<Rgb>((under, layer) => {
    const [name, percent = '100'] = layer.split('/')
    const color = rgb(colors[name as ThemeColor])
    return color.map((channel, index) => (channel * Number(percent)) / 100 + under[index]! * (1 - Number(percent) / 100)) as Rgb
  }, [0, 0, 0])
}

const page: Ground[] = [['tg-bg'], ['tg-section']]
const on = (grounds: Ground[], ...layers: string[]): Ground[] => grounds.map((ground) => [...ground, ...layers])
const chosen = on(page, 'tg-button/10')
const boxes = [...chosen, ...on(page, 'tg-danger/10')]
const notes = [...boxes, ...on(page, 'warning/10'), ...on(page, 'warning/15'), ...on(page, 'warning/20'), ...on(page, 'success/10')]

/** What the components draw on what, and the least contrast: 4.5 for text, 3 for an icon or the border of a control. */
const pairs: { what: string; ink: ThemeColor; grounds: Ground[]; least?: number }[] = [
  { what: 'text', ink: 'tg-text', grounds: [...page, ...notes, ...on(page, 'tg-button/15'), ...on(page, 'tg-hint/15'), ...on(page, 'tg-hint/20')] },
  { what: 'gray text', ink: 'tg-hint', grounds: [...page, ...chosen] },
  { what: 'error text', ink: 'tg-danger', grounds: [...page, ...chosen] },
  { what: 'the current tab, a link in a text', ink: 'tg-link', grounds: page },
  { what: 'an icon in a tinted box', ink: 'tg-link', grounds: [...chosen, ...on(page, 'tg-button/15')], least: 3 },
  { what: 'a text button', ink: 'tg-link-ink', grounds: [...page, ...notes] },
  { what: 'a tinted button or badge', ink: 'tg-link-ink', grounds: [...on(page, 'tg-button/15'), ...on(boxes, 'tg-button/15')] },
  { what: 'an alert', ink: 'tg-danger-ink', grounds: [...page, ...on(page, 'tg-danger/10')] },
  { what: 'a red button or badge', ink: 'tg-danger-ink', grounds: [...on(page, 'tg-danger/12'), ...on(page, 'tg-danger/10', 'tg-danger/12'), ...on(page, 'tg-danger/15')] },
  { what: 'the primary button', ink: 'tg-button-text', grounds: [['tg-button']] },
  { what: 'the banner', ink: 'tg-button-text', grounds: [['tg-hero-from'], ['tg-hero-to'], ['tg-hero-tint']] },
  { what: 'the button on the banner', ink: 'tg-hero-to', grounds: [['tg-button-text']] },
  { what: 'green text or badge', ink: 'success', grounds: [...page, ...on(page, 'success/15')] },
  { what: 'amber text or badge', ink: 'warning', grounds: [...page, ...on(page, 'warning/10'), ...on(page, 'warning/15')] },
  { what: 'text on solid green', ink: 'tg-bg', grounds: [['success']] },
  { what: 'a picked chip', ink: 'tg-bg', grounds: [['tg-text']] },
  { what: 'the border of a field', ink: 'tg-control', grounds: [...page, ...chosen], least: 3 },
]

/** The pairs that are too weak, in words. */
function weak(colors: ThemeColors): string[] {
  return pairs.flatMap(({ what, ink, grounds, least = 4.5 }) =>
    grounds.flatMap((ground) => {
      const ratio = contrast(rgb(colors[ink]), paint(ground, colors))
      return ratio >= least ? [] : [`${what}: ${ink} ${colors[ink]} on ${ground.join(' + ')} is ${ratio.toFixed(2)}, needs ${least}`]
    }),
  )
}

it('measures contrast as WCAG does', () => {
  expect(contrast(rgb('#000000'), rgb('#ffffff'))).toBeCloseTo(21, 5)
  expect(contrast(rgb('#767676'), rgb('#ffffff'))).toBeCloseTo(4.54, 2)
  expect(contrast(rgb('#777777'), rgb('#ffffff'))).toBeCloseTo(4.48, 2)
})

describe.each(telegramThemes)("Telegram's %s theme", (_name, theme) => {
  const colors = themeColors(theme)

  it('reads well everywhere: 4.5:1 for text, 3:1 for icons and the borders of controls', () => {
    expect(weak(colors)).toEqual([])
  })

  it("keeps Telegram's own backgrounds, text and button text", () => {
    expect(colors).toMatchObject({
      'tg-bg': theme.bg_color,
      'tg-section': theme.secondary_bg_color,
      'tg-text': theme.text_color,
      'tg-button-text': theme.button_text_color,
    })
  })
})

describe('the colors of a theme', () => {
  it('leaves a color that reads well exactly as Telegram gives it', () => {
    const dark = themeColors(new Map(telegramThemes).get('iOS dark')!)
    expect(dark['tg-hint']).toBe('#98989e')
    expect(dark['tg-link']).toBe('#3e88f7')

    const strong = themeColors(telegramTheme('#ffffff #ffffff #000000 #555555 #0000c0 #0000c0 #ffffff #900000'))
    expect(strong).toMatchObject({
      'tg-hint': '#555555',
      'tg-link': '#0000c0',
      'tg-link-ink': '#0000c0',
      'tg-button': '#0000c0',
      'tg-danger': '#900000',
      'tg-danger-ink': '#900000',
    })
    expect(weak(strong)).toEqual([])
  })

  it('moves a weak color only as far as it needs', () => {
    const colors = themeColors(new Map(telegramThemes).get('iOS light')!)
    const least = (ink: ThemeColor) =>
      Math.min(...pairs.filter((pair) => pair.ink === ink && !pair.least).flatMap((pair) => pair.grounds.map((ground) => contrast(rgb(colors[ink]), paint(ground, colors)))))
    for (const ink of ['tg-hint', 'tg-link', 'tg-link-ink', 'tg-danger', 'tg-danger-ink', 'success', 'warning'] as const) {
      expect(least(ink), ink).toBeGreaterThanOrEqual(4.5)
      expect(least(ink), ink).toBeLessThan(4.7)
    }
    expect(contrast(rgb(colors['tg-button']), rgb('#ffffff'))).toBeLessThan(4.7)
  })

  it.each([
    ['sepia', '#f4ecd8 #e9dfc6 #5b4636 #b3a084 #c08a3e #c08a3e #ffffff #d9534f'],
    ['pink', '#fff0f5 #ffe1ec #4a2436 #d9a3b8 #ff69b4 #ff69b4 #ffffff #ff5c5c'],
    ['a yellow button with black text', '#101418 #1b2127 #ffffff #55606b #f5c400 #f5c400 #000000 #a02020'],
    ['a pale button with its text as pale', '#ffffff #f7f7f7 #222222 #dddddd #cfe8ff #cfe8ff #e8f4ff #ffd0d0'],
    ['a text as pale as its gray', '#ffffff #fafafa #bbbbbb #bbbbbb #bbbbbb #bbbbbb #bbbbbb #bbbbbb'],
    ['all black', '#000000 #000000 #000000 #000000 #000000 #000000 #000000 #000000'],
  ])('reads well in a custom theme: %s', (_name, colors) => {
    expect(weak(themeColors(telegramTheme(colors)))).toEqual([])
  })

  it('reads well in any custom theme on a light or a dark background', () => {
    // A small fixed generator: the same themes on every run.
    let seed = 20261222
    const next = (from: number, to: number) => {
      seed = (seed * 48271) % 2147483647
      return from + (seed % (to - from + 1))
    }
    const color = (from: number, to: number) => `#${[0, 1, 2].map(() => next(from, to).toString(16).padStart(2, '0')).join('')}`
    for (let round = 0; round < 300; round++) {
      const [from, to] = round % 2 === 0 ? [205, 255] : [0, 50]
      const theme = [color(from, to), color(from, to), ...Array.from({ length: 6 }, () => color(0, 255))].join(' ')
      expect(weak(themeColors(telegramTheme(theme))), theme).toEqual([])
    }
  })

  it('takes plain colors for what an older Telegram does not send or sends wrong', () => {
    const older: TelegramTheme = { bg_color: '#17212b', text_color: '#f5f5f5', hint_color: 'gray', link_color: undefined, button_color: '#5288C1' }
    const colors = themeColors(older)
    expect(weak(colors)).toEqual([])
    expect(colors['tg-bg']).toBe('#17212b')
    expect(weak(themeColors({}))).toEqual([])
  })
})

/** The declarations of a CSS block as `{ name: value }`. */
function block(selector: string): Record<string, string> {
  const start = css.indexOf(`${selector} {`)
  expect(start, selector).toBeGreaterThan(-1)
  return Object.fromEntries([...css.slice(start, css.indexOf('}', start)).matchAll(/--([\w-]+):\s*([^;]+);/g)].map((match) => [match[1]!, match[2]!.trim()]))
}

describe('index.css', () => {
  it('has a token for every color of the theme', () => {
    const tokens = block('@theme')
    for (const name of Object.keys(themeColors({}))) expect(tokens, name).toHaveProperty(`color-${name}`)
  })

  // Without Telegram (the courier's page, a browser) nothing corrects them: they have to read well as they are.
  it.each([
    ['light', ':root', '#ffffff'],
    ['dark', ":root[data-scheme='dark']", '#1e1e1e'],
    ['dark', ':root:not([data-scheme])', '#1e1e1e'],
  ])('has the same plain %s colors as the code (%s)', (_scheme, selector, background) => {
    const colors = themeColors({ bg_color: background })
    expect(block(selector)).toEqual({
      hint: colors['tg-hint'],
      link: colors['tg-link'],
      'link-ink': colors['tg-link-ink'],
      button: colors['tg-button'],
      danger: colors['tg-danger'],
      'danger-ink': colors['tg-danger-ink'],
      control: colors['tg-control'],
      success: colors.success,
      warning: colors.warning,
    })
  })
})

it('knows every tint the components use', () => {
  const known = new Set(pairs.flatMap((pair) => pair.grounds.flat()))
  const used = Object.values(components).flatMap((source) => [...source.matchAll(/\bbg-((?:tg-[a-z-]+|success|warning)\/\d+)/g)].map((match) => match[1]!))
  expect(used.length).toBeGreaterThan(20)
  // The bars of the cook's chart: no text on them, and the list under it says the same.
  expect([...new Set(used)].filter((tint) => !known.has(tint)).sort()).toEqual(['tg-hint/30'])
})
