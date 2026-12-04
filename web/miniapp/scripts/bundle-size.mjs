// SPEC "Texnik talablar": the Mini App's JS bundle is under 250 KB gzip. `npm run build` runs this after
// `vite build` and fails when the sum of every JS file in dist/assets (lazy chunks included) is over the limit.
import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

export const LIMIT_BYTES = 250 * 1024

/** @param {string} distDir */
export function checkBundle(distDir) {
  const assets = join(distDir, 'assets')
  const files = readdirSync(assets).filter((name) => name.endsWith('.js')).sort()
  const gzipBytes = files.reduce((sum, name) => sum + gzipSync(readFileSync(join(assets, name)), { level: 9 }).length, 0)
  return { files, gzipBytes, ok: gzipBytes <= LIMIT_BYTES }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const result = checkBundle(process.argv[2] ?? 'dist')
  const kb = (bytes) => (bytes / 1024).toFixed(1)
  console.log(`JS gzip: ${kb(result.gzipBytes)} KB in ${result.files.length} files (limit ${kb(LIMIT_BYTES)} KB)`)
  if (!result.ok) {
    console.error('Bundle is over the 250 KB gzip limit.')
    process.exit(1)
  }
}
