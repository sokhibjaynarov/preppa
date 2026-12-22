// The admin panel's first-screen budget: the entry chunk and its static imports, gzip. Pages are lazy
// (AppRoutes.tsx), so growth here means something heavy slipped into what every visit downloads.
// `npm run build` runs this after `vite build` and fails when it is over.
import { basename } from 'node:path'
import { fileURLToPath } from 'node:url'
import { kb, readBundle } from '../../scripts/bundle-chunks.mjs'

export const ENTRY_LIMIT_BYTES = 385 * 1024

/** @param {string} distDir */
export function checkBundle(distDir) {
  const { gzip, eager } = readBundle(distDir)
  const entryFiles = eager.map((chunk) => basename(chunk.file)).filter((name) => name.endsWith('.js'))
  const entryGzipBytes = entryFiles.reduce((sum, name) => sum + gzip(name), 0)
  const problems = []
  if (entryFiles.length === 0) problems.push('No entry chunk in the manifest (vite.config.ts `build.manifest`).')
  if (entryGzipBytes > ENTRY_LIMIT_BYTES) {
    problems.push(`First-screen JS is ${kb(entryGzipBytes)} KB gzip, over the ${kb(ENTRY_LIMIT_BYTES)} KB limit.`)
  }
  return { entryFiles, entryGzipBytes, problems, ok: problems.length === 0 }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const result = checkBundle(process.argv[2] ?? 'dist')
  console.log(`First-screen JS gzip: ${kb(result.entryGzipBytes)} KB (limit ${kb(ENTRY_LIMIT_BYTES)} KB)`)
  for (const problem of result.problems) console.error(problem)
  if (!result.ok) process.exit(1)
}
