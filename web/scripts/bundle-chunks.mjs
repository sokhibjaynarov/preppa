// What both bundle budgets (web/miniapp and web/admin, `npm run build`) read from a `vite build` output:
// the files, their gzip size and what the entry loads before the first screen.
import { existsSync, readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import { gzipSync } from 'node:zlib'

/** @typedef {{ file: string, name?: string, isEntry?: boolean, imports?: string[] }} Chunk */

/** @param {number} bytes */
export const kb = (bytes) => (bytes / 1024).toFixed(1)

/** @param {string} distDir */
export function readBundle(distDir) {
  const assets = join(distDir, 'assets')
  const manifestPath = join(distDir, '.vite', 'manifest.json')
  /** @type {Record<string, Chunk>} */
  const manifest = existsSync(manifestPath) ? JSON.parse(readFileSync(manifestPath, 'utf8')) : {}
  const files = readdirSync(assets).filter((name) => name.endsWith('.js')).sort()
  /** @param {string} name */
  const read = (name) => readFileSync(join(assets, name), 'utf8')
  /** @param {string} name */
  const gzip = (name) => gzipSync(readFileSync(join(assets, name)), { level: 9 }).length

  // The entry chunk and everything it imports statically load with the first screen.
  /** @type {Set<string>} */
  const eager = new Set()
  /** @param {string} key */
  const visit = (key) => {
    if (eager.has(key) || !manifest[key]) return
    eager.add(key)
    for (const next of manifest[key].imports ?? []) visit(next)
  }
  for (const [key, chunk] of Object.entries(manifest)) if (chunk.isEntry) visit(key)

  return { manifest, files, read, gzip, eager: [...eager].map((key) => manifest[key]) }
}
