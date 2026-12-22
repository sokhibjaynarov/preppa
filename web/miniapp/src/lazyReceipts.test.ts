import { existsSync, readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { describe, expect, it } from 'vitest'

// SPEC "Qabul mezonlari" (16-qadam): the receipt screens are lazy chunks. Walks the static imports from the entry, the
// ones a bundler puts into the first download: a receipt screen must be behind a dynamic `import()` somewhere.

const src = resolve(import.meta.dirname)

function staticImports(file: string): string[] {
  const code = readFileSync(file, 'utf8')
  const found = code.matchAll(/^(?:import|export)\s+(?!type\s)(?:[^'"]*?\sfrom\s+)?['"](\.[^'"]+)['"]/gm)
  return [...found]
    .map((match) => resolve(dirname(file), match[1]!))
    .filter((path) => /\.tsx?$/.test(path) && existsSync(path))
}

function reachableStatically(entry: string): Set<string> {
  const seen = new Set<string>()
  const queue = [entry]
  while (queue.length > 0) {
    const file = queue.pop()!
    if (seen.has(file)) continue
    seen.add(file)
    queue.push(...staticImports(file))
  }
  return seen
}

describe('the receipt screens stay lazy', () => {
  it('are not in what the entry loads', () => {
    const eager = reachableStatically(resolve(src, 'main.tsx'))

    expect(eager).toContain(resolve(src, 'App.tsx')) // the walk follows imports
    for (const screen of ['cook/screens/ReceiptScreen.tsx', 'customer/ReceiptSection.tsx']) {
      const path = resolve(src, screen)
      expect(existsSync(path), screen).toBe(true)
      expect(eager, screen).not.toContain(path)
    }
  })
})
