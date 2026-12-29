/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

// A cook picks one of six colors for the site: each reads well (WCAG AA) in the light and in the dark. Read from disk: Vitest
// serves CSS imports empty.
const css = readFileSync(`${process.cwd()}/src/store/store.css`, 'utf8')
// Not imported: the image's build type checks this file without web/contract.
const contract = JSON.parse(readFileSync(`${process.cwd()}/../contract/openapi.json`, 'utf8')) as { components: { schemas: { SiteAccent: { enum: string[] } } } }
const base = readFileSync(`${process.cwd()}/src/index.css`, 'utf8')

type Rgb = [number, number, number]
const rgb = (color: string) => [1, 3, 5].map((start) => Number.parseInt(color.slice(start, start + 2), 16)) as Rgb
const over = (color: Rgb, share: number, under: Rgb) => color.map((channel, index) => channel * share + under[index]! * (1 - share)) as Rgb

function contrast(one: Rgb, other: Rgb): number {
  const [lighter, darker] = [one, other]
    .map((color) => color.map((channel) => channel / 255).map((value) => (value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4)))
    .map(([red, green, blue]) => 0.2126 * red! + 0.7152 * green! + 0.0722 * blue! + 0.05)
    .sort((a, b) => b - a)
  return lighter! / darker!
}

/** The hex colors a block of the stylesheet sets. */
function block(text: string, start: string): Record<string, string> {
  const from = text.indexOf(`${start} {`)
  expect(from, start).toBeGreaterThanOrEqual(0)
  return Object.fromEntries([...text.slice(from, text.indexOf('}', from)).matchAll(/--([\w-]+): (#[\da-f]{6});/g)].map((match) => [match[1]!, match[2]!]))
}

const plain = block(css, ':root')
const night = block(css.slice(css.indexOf('@media (prefers-color-scheme: dark)')), ':root')
const accents = ['berry', 'orange', 'green', 'teal', 'blue', 'plum']

it("has the server's colors", () => {
  expect([...contract.components.schemas.SiteAccent.enum].sort()).toEqual([...accents].sort())
})

it("are the ones the cook's panel offers", () => {
  const offered = block(base, '@theme')
  expect(accents.map((accent) => offered[`color-site-${accent}`])).toEqual(
    accents.map((accent) => (accent === 'berry' ? plain : block(css, `:root[data-accent='${accent}']`)).accent),
  )
})

describe.each(accents)('%s', (accent) => {
  const own = { ...plain, ...(accent === 'berry' ? {} : block(css, `:root[data-accent='${accent}']`)) }

  it.each(['light', 'dark'])('reads well in the %s', (scheme) => {
    const dark = scheme === 'dark'
    const colors = { ...own, ...(dark ? night : {}) }
    const page = rgb(colors['tg-theme-bg-color']!)
    const shade = rgb(dark ? own['shade-dark']! : own.shade!)
    const link = rgb(dark ? own['accent-pale']! : own.accent!)
    const button = rgb(own.accent!)
    const own2 = block(base, dark ? ":root[data-scheme='dark']" : ':root')
    const pairs: [string, Rgb, Rgb][] = [
      ['white on the header and the button', [255, 255, 255], button],
      ...[page, shade].flatMap((ground): [string, Rgb, Rgb][] => [
        ['text', rgb(colors['tg-theme-text-color']!), ground],
        ['gray text', rgb(colors['tg-theme-hint-color']!), ground],
        ['a heading, a link', link, ground],
        ['a tinted button', link, over(button, 0.15, ground)],
        ['sold out', rgb(own2.danger!), ground],
        ['a saving, a bonus', rgb(own2.success!), ground],
      ]),
      ['a saving on the bonus line', rgb(own2.success!), over(rgb(own2.success!), 0.1, page)],
    ]
    expect(pairs.filter(([, ink, ground]) => contrast(ink, ground) < 4.5).map(([what, ink, ground]) => `${what}: ${contrast(ink, ground).toFixed(2)}`)).toEqual([])
  })
})
