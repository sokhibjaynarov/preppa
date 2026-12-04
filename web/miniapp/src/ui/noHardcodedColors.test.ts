import { describe, expect, it } from 'vitest'

// Colors come only from the `@theme` tokens in index.css (Telegram's --tg-theme-* plus success/warning): a fixed
// white or hex color in a component disappears in one of the two Telegram themes.
const sources = import.meta.glob<string>(['/src/**/*.tsx', '!/src/**/*.test.tsx'], { query: '?raw', import: 'default', eager: true })

describe('component colors', () => {
  it('finds the component sources', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(20)
  })

  it('uses theme tokens only: no hex colors, no fixed white or black', () => {
    for (const [path, source] of Object.entries(sources)) {
      expect(source, path).not.toMatch(/#[0-9a-fA-F]{3,8}\b|\b(bg|text|border|from|to|via)-(white|black)\b/)
    }
  })
})
