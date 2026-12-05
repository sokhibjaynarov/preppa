// SPEC "Texnik talablar" and "Manzillar va xarita": the Mini App's main JS (every JS file but the map chunk, lazy
// chunks included) is under 250 KB gzip; MapLibre lives only in the lazy `map` chunk (vite.config.ts), under 300 KB
// gzip, and never in the entry chunk or its static imports (the menu, cart and orders screens must not load it).
// `npm run build` runs this after `vite build` (which writes dist/.vite/manifest.json) and fails on any problem.
import { existsSync, readFileSync, readdirSync } from 'node:fs'
import { basename, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

export const MAIN_LIMIT_BYTES = 250 * 1024
export const MAP_LIMIT_BYTES = 300 * 1024

/** MapLibre's license banner, kept in the build (BSD-3-Clause asks for it). */
const MAPLIBRE_MARK = 'MapLibre GL JS'

const kb = (bytes) => (bytes / 1024).toFixed(1)

/** @param {string} distDir */
export function checkBundle(distDir) {
  const assets = join(distDir, 'assets')
  const manifestPath = join(distDir, '.vite', 'manifest.json')
  /** @type {Record<string, { file: string, name?: string, isEntry?: boolean, imports?: string[] }>} */
  const manifest = existsSync(manifestPath) ? JSON.parse(readFileSync(manifestPath, 'utf8')) : {}
  const problems = []

  const files = readdirSync(assets).filter((name) => name.endsWith('.js')).sort()
  const gzip = (name) => gzipSync(readFileSync(join(assets, name)), { level: 9 }).length
  const isMapChunk = (chunk) => chunk.name === 'map'
  const mapFiles = Object.values(manifest).filter(isMapChunk).map((chunk) => basename(chunk.file)).sort()
  const mainFiles = files.filter((name) => !mapFiles.includes(name))
  const mainGzipBytes = mainFiles.reduce((sum, name) => sum + gzip(name), 0)
  const mapGzipBytes = mapFiles.reduce((sum, name) => sum + gzip(name), 0)

  if (mainGzipBytes > MAIN_LIMIT_BYTES) problems.push(`Main JS is ${kb(mainGzipBytes)} KB gzip, over the ${kb(MAIN_LIMIT_BYTES)} KB limit.`)
  if (mapGzipBytes > MAP_LIMIT_BYTES) problems.push(`Map chunk is ${kb(mapGzipBytes)} KB gzip, over the ${kb(MAP_LIMIT_BYTES)} KB limit.`)
  if (mapFiles.length === 0) problems.push('No map chunk: MapLibre must be split into its own lazy `map` chunk (vite.config.ts).')
  else if (!mapFiles.some((name) => readFileSync(join(assets, name), 'utf8').includes(MAPLIBRE_MARK))) {
    problems.push("The map chunk lost MapLibre's license banner: keep legal comments (vite.config.ts `comments.legal`).")
  }

  // The entry chunk and everything it imports statically load with the first screen.
  const eager = new Set()
  const visit = (key) => {
    if (eager.has(key) || !manifest[key]) return
    eager.add(key)
    for (const next of manifest[key].imports ?? []) visit(next)
  }
  for (const [key, chunk] of Object.entries(manifest)) if (chunk.isEntry) visit(key)
  for (const key of eager) {
    const chunk = manifest[key]
    const name = basename(chunk.file)
    if (isMapChunk(chunk)) problems.push(`MapLibre (${name}) is a static import of the entry chunk: import it only through src/map/loadMap.ts.`)
    else if (name.endsWith('.js') && readFileSync(join(assets, name), 'utf8').includes(MAPLIBRE_MARK)) {
      problems.push(`MapLibre is bundled into ${name}, which loads with the first screen.`)
    }
  }

  return { mainFiles, mainGzipBytes, mapFiles, mapGzipBytes, problems, ok: problems.length === 0 }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const result = checkBundle(process.argv[2] ?? 'dist')
  console.log(`Main JS gzip: ${kb(result.mainGzipBytes)} KB in ${result.mainFiles.length} files (limit ${kb(MAIN_LIMIT_BYTES)} KB)`)
  console.log(`Map chunk gzip: ${kb(result.mapGzipBytes)} KB in ${result.mapFiles.length} files (limit ${kb(MAP_LIMIT_BYTES)} KB)`)
  for (const problem of result.problems) console.error(problem)
  if (!result.ok) process.exit(1)
}
