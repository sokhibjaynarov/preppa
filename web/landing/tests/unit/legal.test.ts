import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { describe, it } from 'node:test'
import { legalDocument } from '../../src/legal/index.ts'

// The Uzbek text is the binding one: Russian and English say the same things, section by section.
describe('privacy policy and terms', () => {
  for (const name of ['privacy', 'terms'] as const) {
    it(`${name} has the same sections, paragraphs and list items in every language`, () => {
      const shape = (lang: 'uz' | 'ru' | 'en') =>
        legalDocument(lang, name, { analytics: true }).sections.map((section) => [section.paragraphs?.length ?? 0, section.items?.length ?? 0])
      assert.deepEqual(shape('ru'), shape('uz'))
      assert.deepEqual(shape('en'), shape('uz'))
    })
  }

  // A button renamed in the Mini App is renamed here too. The page has typographic apostrophes, the app straight ones.
  it('privacy tells where the data is deleted in the words of the Mini App', () => {
    const straight = (text: string) => text.replace(/[ʼʻ’]/g, "'")
    for (const lang of ['uz', 'ru', 'en'] as const) {
      const app = readFileSync(new URL(`../../../miniapp/src/i18n/${lang}.ts`, import.meta.url), 'utf8')
      const policy = straight(legalDocument(lang, 'privacy', { analytics: false }).sections.flatMap((section) => section.paragraphs ?? []).join('\n'))
      for (const key of ['custProfileTitle', 'forgetMe']) {
        const label = new RegExp(`^  ${key}: (["'])(.+)\\1,$`, 'm').exec(app)?.[2]
        assert.ok(label, `${lang}: the Mini App has ${key}`)
        assert.match(policy, new RegExp(`[“«]${label}[”»]`), `${lang}: ${label}`)
      }
    }
  })
})
