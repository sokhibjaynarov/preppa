// The cooks' sites open from Instagram on mobile data: their script is under 130 KB gzip and carries neither MapLibre nor
// Telegram's SDK. `npm run build` runs this last. Caddy serves exactly these two files (deploy/caddy/Caddyfile).
import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

export const LIMIT_BYTES = 130 * 1024

/** @param {string} distDir */
export function checkStore(distDir) {
  const files = readdirSync(distDir).sort()
  const script = readFileSync(join(distDir, 'store.js'))
  const bytes = gzipSync(script, { level: 9 }).length
  const problems = []
  if (files.join() !== 'store.css,store.js') problems.push(`Expected store.css and store.js only, found ${files.join(', ')}.`)
  if (bytes > LIMIT_BYTES) problems.push(`store.js is ${(bytes / 1024).toFixed(1)} KB gzip, over ${LIMIT_BYTES / 1024} KB.`)
  for (const [mark, what] of [['maplibre', 'MapLibre'], ['tgWebApp', "Telegram's SDK"]]) {
    if (script.includes(mark)) problems.push(`store.js carries ${what}.`)
  }
  return { bytes, problems }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const { bytes, problems } = checkStore(process.argv[2] ?? 'dist-store')
  console.log(`Store JS gzip: ${(bytes / 1024).toFixed(1)} KB (limit ${LIMIT_BYTES / 1024} KB)`)
  for (const problem of problems) console.error(problem)
  if (problems.length > 0) process.exit(1)
}
