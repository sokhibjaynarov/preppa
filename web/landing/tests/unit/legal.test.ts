import assert from 'node:assert/strict'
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
})
