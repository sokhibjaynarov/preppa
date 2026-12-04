import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { randomBytes } from 'node:crypto'
import { afterEach, describe, expect, it } from 'vitest'
import { LIMIT_BYTES, checkBundle } from './bundle-size.mjs'

let dir = ''

afterEach(() => {
  if (dir) rmSync(dir, { recursive: true, force: true })
})

function dist(files: Record<string, string | Buffer>): string {
  dir = mkdtempSync(join(tmpdir(), 'bundle-'))
  mkdirSync(join(dir, 'assets'))
  for (const [name, content] of Object.entries(files)) writeFileSync(join(dir, 'assets', name), content)
  return dir
}

describe('bundle size check', () => {
  it('sums the gzip size of every JS file (lazy chunks included), not CSS', () => {
    const result = checkBundle(dist({ 'index.js': 'a'.repeat(10_000), 'Today.js': 'b'.repeat(10_000), 'index.css': randomBytes(50_000) }))

    expect(result.files).toEqual(['Today.js', 'index.js'])
    expect(result.gzipBytes).toBeGreaterThan(0)
    expect(result.gzipBytes).toBeLessThan(1_000)
    expect(result.ok).toBe(true)
  })

  it('fails over 250 KB gzip', () => {
    // Random bytes do not compress: 300 KB stays about 300 KB.
    const result = checkBundle(dist({ 'index.js': randomBytes(300 * 1024) }))

    expect(LIMIT_BYTES).toBe(250 * 1024)
    expect(result.ok).toBe(false)
  })
})
