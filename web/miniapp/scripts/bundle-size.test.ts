import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { randomBytes } from 'node:crypto'
import { afterEach, describe, expect, it } from 'vitest'
import { MAIN_LIMIT_BYTES, MAP_LIMIT_BYTES, checkBundle } from './bundle-size.mjs'

let dir = ''

afterEach(() => {
  if (dir) rmSync(dir, { recursive: true, force: true })
})

type Chunk = { file: string; name?: string; isEntry?: boolean; imports?: string[]; dynamicImports?: string[] }

/** A fake `vite build` output: files in dist/assets and the manifest (dist/.vite/manifest.json). */
function dist(files: Record<string, string | Buffer>, manifest: Record<string, Chunk>): string {
  dir = mkdtempSync(join(tmpdir(), 'bundle-'))
  mkdirSync(join(dir, 'assets'))
  mkdirSync(join(dir, '.vite'))
  for (const [name, content] of Object.entries(files)) writeFileSync(join(dir, 'assets', name), content)
  writeFileSync(join(dir, '.vite', 'manifest.json'), JSON.stringify(manifest))
  return dir
}

const banner = '/**\n * MapLibre GL JS\n * @license 3-Clause BSD.\n */\n'

/** The healthy shape: the entry imports React statically and the map screen dynamically; the map chunk is lazy. */
function healthy(overrides: { index?: string | Buffer; map?: string | Buffer } = {}) {
  return dist(
    {
      'index-a.js': overrides.index ?? 'a'.repeat(10_000),
      'vendor-b.js': 'b'.repeat(10_000),
      'AddressForm-c.js': 'c'.repeat(5_000),
      'map-d.js': overrides.map ?? banner + 'd'.repeat(10_000),
      'index-a.css': randomBytes(50_000),
    },
    {
      'index.html': { file: 'assets/index-a.js', name: 'index', isEntry: true, imports: ['_vendor-b.js'], dynamicImports: ['src/AddressForm.tsx'] },
      '_vendor-b.js': { file: 'assets/vendor-b.js', name: 'vendor' },
      'src/AddressForm.tsx': { file: 'assets/AddressForm-c.js', name: 'AddressForm', imports: ['_vendor-b.js'], dynamicImports: ['_map-d.js'] },
      '_map-d.js': { file: 'assets/map-d.js', name: 'map' },
    },
  )
}

describe('bundle size check', () => {
  it('measures the main JS (every file but the map chunk, lazy chunks included) and the map chunk apart, not CSS', () => {
    const result = checkBundle(healthy())

    expect(result.mainFiles).toEqual(['AddressForm-c.js', 'index-a.js', 'vendor-b.js'])
    expect(result.mapFiles).toEqual(['map-d.js'])
    expect(result.mainGzipBytes).toBeGreaterThan(0)
    expect(result.mainGzipBytes).toBeLessThan(1_000)
    expect(result.mapGzipBytes).toBeGreaterThan(0)
    expect(result.problems).toEqual([])
    expect(result.ok).toBe(true)
  })

  it('fails when the main JS is over 250 KB gzip', () => {
    // Random bytes do not compress: 251 KB stays about 251 KB.
    const result = checkBundle(healthy({ index: randomBytes(251 * 1024) }))

    expect(MAIN_LIMIT_BYTES).toBe(250 * 1024)
    expect(result.ok).toBe(false)
    expect(result.problems.join('\n')).toMatch(/Main JS/)
  })

  it('fails when the map chunk is over 300 KB gzip', () => {
    const result = checkBundle(healthy({ map: Buffer.concat([Buffer.from(banner), randomBytes(301 * 1024)]) }))

    expect(MAP_LIMIT_BYTES).toBe(300 * 1024)
    expect(result.ok).toBe(false)
    expect(result.problems.join('\n')).toMatch(/Map chunk/)
  })

  it('fails when the entry chunk statically imports the map chunk', () => {
    const root = healthy()
    writeFileSync(
      join(root, '.vite', 'manifest.json'),
      JSON.stringify({
        'index.html': { file: 'assets/index-a.js', name: 'index', isEntry: true, imports: ['_vendor-b.js'] },
        '_vendor-b.js': { file: 'assets/vendor-b.js', name: 'vendor', imports: ['_map-d.js'] },
        '_map-d.js': { file: 'assets/map-d.js', name: 'map' },
      }),
    )

    const result = checkBundle(root)

    expect(result.ok).toBe(false)
    expect(result.problems.join('\n')).toMatch(/MapLibre/)
  })

  it('fails when MapLibre got bundled into the entry chunk itself', () => {
    const result = checkBundle(healthy({ index: banner + 'a'.repeat(10_000) }))

    expect(result.ok).toBe(false)
    expect(result.problems.join('\n')).toMatch(/MapLibre/)
  })

  it("fails when the map chunk lost MapLibre's license banner (BSD-3-Clause)", () => {
    const result = checkBundle(healthy({ map: 'd'.repeat(10_000) }))

    expect(result.ok).toBe(false)
    expect(result.problems.join('\n')).toMatch(/license/)
  })

  it('fails without a map chunk: MapLibre must stay in its own lazy chunk', () => {
    const root = dist(
      { 'index-a.js': 'a'.repeat(1_000) },
      { 'index.html': { file: 'assets/index-a.js', name: 'index', isEntry: true } },
    )

    expect(checkBundle(root).ok).toBe(false)
  })
})
