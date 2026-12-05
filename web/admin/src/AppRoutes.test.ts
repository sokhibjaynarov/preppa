import { describe, expect, it } from 'vitest'
import source from './AppRoutes.tsx?raw'

describe('AppRoutes', () => {
  it('has no static import of a page module, in single- or multi-line form', () => {
    // `import X from '…'`, `import { A,\n B } from '…'`, `import type …`; a dynamic `import('…')` has no `from`.
    const staticImports = [...source.matchAll(/\bimport\s+(?:type\s+)?[\w*{}\s,]+?\s*from\s*['"]([^'"]+)['"]/g)].map(
      (match) => match[1],
    )
    expect(staticImports.length).toBeGreaterThan(0)
    expect(staticImports.filter((path) => path.startsWith('./pages/'))).toEqual([])
    expect([...source.matchAll(/\bimport\s*['"]\.\/pages\//g)]).toEqual([])
  })

  it('declares every component used as a route element as lazy(() => import("./pages/…"))', () => {
    const elements = [...source.matchAll(/element=\{\s*<(\w+)\s*\/>\s*\}/g)].map((match) => match[1])
    expect(elements.length).toBeGreaterThan(0)
    for (const component of elements) {
      expect(source, `${component} must be lazy`).toMatch(
        new RegExp(`const ${component}\\s*=\\s*lazy\\(\\s*\\(\\)\\s*=>\\s*import\\(\\s*['"]\\./pages/[^'"]+['"]\\s*\\)`),
      )
    }
  })
})
