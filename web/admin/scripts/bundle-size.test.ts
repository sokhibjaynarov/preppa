import { randomBytes } from 'node:crypto'
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { afterEach, describe, expect, it } from 'vitest'
import { checkBundle, ENTRY_LIMIT_BYTES } from './bundle-size.mjs'

let dir = ''

afterEach(() => {
  if (dir) rmSync(dir, { recursive: true, force: true })
})

/** A fake `vite build`: an entry, its static import and a lazy page, each of the given size (random: gzip keeps it). */
function dist(entry: number, vendor: number, page: number): string {
  dir = mkdtempSync(join(tmpdir(), 'admin-bundle-'))
  mkdirSync(join(dir, 'assets'))
  mkdirSync(join(dir, '.vite'))
  for (const [name, size] of [['index.js', entry], ['vendor.js', vendor], ['page.js', page]] as const) {
    writeFileSync(join(dir, 'assets', name), randomBytes(size))
  }
  writeFileSync(
    join(dir, '.vite', 'manifest.json'),
    JSON.stringify({
      'index.html': { file: 'assets/index.js', isEntry: true, imports: ['_vendor.js'], dynamicImports: ['page.tsx'] },
      '_vendor.js': { file: 'assets/vendor.js' },
      'page.tsx': { file: 'assets/page.js' },
    }),
  )
  return dir
}

describe('admin bundle budget', () => {
  it('counts the entry and its static imports, not the lazy pages', () => {
    const result = checkBundle(dist(1000, 2000, ENTRY_LIMIT_BYTES))

    expect(result.entryFiles.sort()).toEqual(['index.js', 'vendor.js'])
    expect(result.ok).toBe(true)
  })

  it('fails when the first screen grows over the limit', () => {
    expect(checkBundle(dist(ENTRY_LIMIT_BYTES / 2, ENTRY_LIMIT_BYTES / 2 + 4096, 10)).ok).toBe(false)
  })
})
