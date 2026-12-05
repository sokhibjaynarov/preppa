/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

// OSM's tile usage policy forbids heavy use of tile.openstreetmap.org: the style (and its tiles) come from
// `Maps:StyleUrl` through GET /api/maps/config, never from a URL written in the Mini App.
const sources = import.meta.glob<string>(['/src/**/*.{ts,tsx,css}', '!/src/map/noOsmTileServer.test.ts'], {
  query: '?raw',
  import: 'default',
  eager: true,
})

describe('map tiles', () => {
  it('finds the sources', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(50)
  })

  it('never point at tile.openstreetmap.org, and no style URL is written in the code', () => {
    const html = readFileSync(`${process.cwd()}/index.html`, 'utf8')
    for (const [path, source] of [...Object.entries(sources), ['index.html', html] as const]) {
      expect(source, path).not.toMatch(/tile\.openstreetmap\.org/)
      expect(source, path).not.toMatch(/openfreemap\.org/)
    }
  })
})
