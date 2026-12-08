import { afterEach, describe, expect, it, vi } from 'vitest'
import { loadAstryxMessages } from './astryxMessages.ts'
import { setLanguage } from './language.ts'

describe('loadAstryxMessages', () => {
  afterEach(() => vi.restoreAllMocks())

  it('gives the Uzbek catalog by default', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')

    const messages = await loadAstryxMessages()

    expect(Object.keys(messages)).toEqual(['uz-Latn-UZ'])
    expect(messages['uz-Latn-UZ']?.['@astryx.field.optional']).toBe('Ixtiyoriy')
  })

  it('loads Astryx’s Russian catalog for a Russian panel', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')

    const messages = await loadAstryxMessages()

    expect(Object.keys(messages)).toEqual(['ru-RU'])
    expect(messages['ru-RU']?.['@astryx.field.optional']).toMatch(/[а-я]/i)
  })

  it('passes no catalog for an English panel: Astryx’s own strings are English', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')
    setLanguage('en')

    expect(await loadAstryxMessages()).toEqual({})
  })

  it('loads the catalog of the language it is given', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')

    expect(Object.keys(await loadAstryxMessages('ru'))).toEqual(['ru-RU'])
    expect(Object.keys(await loadAstryxMessages('uz'))).toEqual(['uz-Latn-UZ'])
  })
})
