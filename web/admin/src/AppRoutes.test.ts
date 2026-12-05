import { describe, expect, it } from 'vitest'
import source from './AppRoutes.tsx?raw'

describe('AppRoutes', () => {
  it('loads every page lazily', () => {
    expect([...source.matchAll(/^import .* from '\.\/pages\//gm)]).toEqual([])
    const pages = [...source.matchAll(/element=\{<(\w+Page) \/>\}/g)].map((match) => match[1])
    expect(pages).toHaveLength(10)
    for (const page of pages) {
      expect(source).toMatch(new RegExp(`const ${page} = lazy\\(`))
    }
  })
})
