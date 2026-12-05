/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

// OSM's tile usage policy forbids heavy use of its own tile servers: the style (and its tiles) come from
// `Maps:StyleUrl` through GET /api/maps/config, never from a URL written in the Mini App.
const sources = import.meta.glob<string>(['/src/**/*.{ts,tsx,css}', '!/src/map/noOsmTileServer.test.ts'], {
  query: '?raw',
  import: 'default',
  eager: true,
})

// Built from parts, so this file itself never carries the host name (the API test scans every source for it).
const osmTiles = new RegExp(['tile', 'openstreetmap', 'org'].join('\\.'))
const openFreeMap = new RegExp(['openfreemap', 'org'].join('\\.'))

describe('map tiles', () => {
  it('finds the sources', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(50)
  })

  it('never point at the OSM tile servers, and no style URL is written in the code', () => {
    const html = readFileSync(`${process.cwd()}/index.html`, 'utf8')
    for (const [path, source] of [...Object.entries(sources), ['index.html', html] as const]) {
      expect(source, path).not.toMatch(osmTiles)
      expect(source, path).not.toMatch(openFreeMap)
    }
  })
})
