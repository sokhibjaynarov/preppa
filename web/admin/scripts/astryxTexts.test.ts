import { pathToFileURL } from 'node:url'
import { build, type Rolldown } from 'vite'
import { beforeAll, describe, expect, it } from 'vitest'
import { loadAstryxMessages } from '../src/i18n/astryxMessages.ts'

type Texts = Record<string, string>

/**
 * The texts Astryx itself shows or announces in this panel, in English. Every Astryx module brings a map of its own
 * (`i18n/generated-english`), and the build keeps the modules the panel uses and drops the rest: no list to keep.
 */
async function shippedTexts(): Promise<Texts> {
  const outputs = [await build({ logLevel: 'silent', build: { write: false } })].flat() as Rolldown.RolldownOutput[]
  const modules = outputs.flatMap(({ output }) => output.flatMap((part) => (part.type === 'chunk' ? Object.keys(part.modules) : [])))
  const maps = modules.filter((id) => /[\\/]i18n[\\/]generated-english[\\/]/.test(id))
  const texts = await Promise.all(maps.map(async (id) => ((await import(pathToFileURL(id).href)) as { default: Texts }).default))
  return Object.assign({}, ...texts) as Texts
}

describe('the texts of the Astryx components in the built panel', () => {
  let shipped: Texts = {}

  beforeAll(async () => {
    shipped = await shippedTexts()
  }, 60_000)

  it('are found', () => {
    // An Astryx that keeps them somewhere else must not leave the test below with nothing to compare.
    expect(shipped['@astryx.button.loading']).toBe('Loading')
  })

  // A text without a translation is shown in English. The English panel needs none: the components bring their own.
  it.each(['uz', 'ru'] as const)('are all translated (%s)', async (language) => {
    const [catalog = {}] = Object.values(await loadAstryxMessages(language))
    const missing = Object.entries(shipped).filter(([key]) => catalog[key] === undefined)
    expect(Object.fromEntries(missing), 'add them to src/i18n/astryxUz.ts and, when Astryx has no Russian, to astryxRu.ts').toEqual({})
  })
})
