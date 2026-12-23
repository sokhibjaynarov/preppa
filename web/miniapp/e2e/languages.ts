import { en } from '../src/i18n/en.ts'
import { ru } from '../src/i18n/ru.ts'
import { uz } from '../src/i18n/uz.ts'

// The walks press the Uzbek buttons. To look at the same screen in Russian and English, its texts are swapped on the page:
// each Uzbek text of the dictionary for the same text of the other language, with what stood in its `{places}` put back.

/** How one Uzbek text is recognized on the page (a pattern with a named group for each place), and what is written instead. */
export type Swap = { from: string; to: string }

const plain = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

function pattern(text: string): string {
  const seen = new Set<string>()
  const parts = text.split(/\{(\w+)\}/).map((part, index) => {
    if (index % 2 === 0) return plain(part)
    if (seen.has(part)) return `\\k<${part}>`
    seen.add(part)
    return `(?<${part}>.+?)`
  })
  return `^${parts.join('')}$`
}

function swaps(dictionary: Record<string, string>): Swap[] {
  const longest = new Map<string, string>()
  for (const [key, text] of Object.entries(uz)) {
    // Two keys may have one Uzbek text: the longer translation is the harder one to fit.
    if (dictionary[key]!.length > (longest.get(text)?.length ?? 0)) longest.set(text, dictionary[key]!)
  }
  // Whole texts first, then those with the most words of their own: "{sum} so'm" would take every line that ends with a sum.
  const own = (text: string) => (text.includes('{') ? text.replace(/\{\w+\}/g, '').length : Infinity)
  return [...longest].sort(([a], [b]) => (own(a) === own(b) ? 0 : own(b) - own(a))).map(([text, to]) => ({ from: pattern(text), to }))
}

/** The texts to swap for each display language: none for Uzbek. */
export const languages: Record<string, Swap[]> = { uz: [], ru: swaps(ru), en: swaps(en) }
