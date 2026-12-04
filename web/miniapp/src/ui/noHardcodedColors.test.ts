/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

// Colors come only from the `@theme` tokens in index.css (Telegram's --tg-theme-* plus success/warning): a fixed
// white or hex color in a component disappears in one of the two Telegram themes.
const sources = import.meta.glob<string>(['/src/**/*.tsx', '!/src/**/*.test.tsx'], { query: '?raw', import: 'default', eager: true })

// Read from disk: Vitest serves CSS imports empty.
const themeCss = readFileSync(`${process.cwd()}/src/index.css`, 'utf8')

describe('component colors', () => {
  it('finds the component sources', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(20)
  })

  it('uses theme tokens only: no hex colors, no fixed white or black', () => {
    for (const [path, source] of Object.entries(sources)) {
      expect(source, path).not.toMatch(/#[0-9a-fA-F]{3,8}\b|\b(bg|text|border|from|to|via)-(white|black)\b/)
    }
  })

  // The production build rewrites light-dark() into a prefers-color-scheme query: the colors would follow the OS
  // theme, and Telegram's own light/dark setting often differs from it.
  it("switches success and warning by Telegram's theme (data-scheme), not by light-dark()", () => {
    expect(themeCss).not.toContain('light-dark(')
    expect(themeCss).toMatch(/:root\[data-scheme='dark'\]\s*\{[^}]*--success:[^}]*--warning:/)
  })
})
