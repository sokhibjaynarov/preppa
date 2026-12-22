// SPEC "Texnik talablar" and "Manzillar va xarita": the Mini App's main JS (every JS file but the map chunk, lazy
// chunks included) is under 250 KB gzip; MapLibre lives only in the lazy `map` chunk (vite.config.ts), under 300 KB
// gzip, and never in the entry chunk or its static imports (the menu, cart and orders screens must not load it).
// `npm run build` runs this after `vite build` (which writes dist/.vite/manifest.json) and fails on any problem.
import { basename } from 'node:path'
import { fileURLToPath } from 'node:url'
import { kb, readBundle } from '../../scripts/bundle-chunks.mjs'

export const MAIN_LIMIT_BYTES = 250 * 1024
export const MAP_LIMIT_BYTES = 300 * 1024

/** MapLibre's license banner, kept in the build (BSD-3-Clause asks for it). */
const MAPLIBRE_MARK = 'MapLibre GL JS'

/** @param {string} distDir */
export function checkBundle(distDir) {
  const { manifest, files, read, gzip, eager } = readBundle(distDir)
  const problems = []

  const isMapChunk = (chunk) => chunk.name === 'map'
  const mapFiles = Object.values(manifest).filter(isMapChunk).map((chunk) => basename(chunk.file)).sort()
  const mainFiles = files.filter((name) => !mapFiles.includes(name))
  const mainGzipBytes = mainFiles.reduce((sum, name) => sum + gzip(name), 0)
  const mapGzipBytes = mapFiles.reduce((sum, name) => sum + gzip(name), 0)

  if (mainGzipBytes > MAIN_LIMIT_BYTES) problems.push(`Main JS is ${kb(mainGzipBytes)} KB gzip, over the ${kb(MAIN_LIMIT_BYTES)} KB limit.`)
  if (mapGzipBytes > MAP_LIMIT_BYTES) problems.push(`Map chunk is ${kb(mapGzipBytes)} KB gzip, over the ${kb(MAP_LIMIT_BYTES)} KB limit.`)
  if (mapFiles.length === 0) problems.push('No map chunk: MapLibre must be split into its own lazy `map` chunk (vite.config.ts).')
  else if (!mapFiles.some((name) => read(name).includes(MAPLIBRE_MARK))) {
    problems.push("The map chunk lost MapLibre's license banner: keep legal comments (vite.config.ts `comments.legal`).")
  }

  for (const chunk of eager) {
    const name = basename(chunk.file)
    if (isMapChunk(chunk)) problems.push(`MapLibre (${name}) is a static import of the entry chunk: import it only through src/map/loadMap.ts.`)
    else if (name.endsWith('.js') && read(name).includes(MAPLIBRE_MARK)) {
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
