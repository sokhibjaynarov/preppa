import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { describe, it } from 'node:test'
import { langs, pagePath } from '../../src/i18n/index.ts'
import type { Lang } from '../../src/i18n/index.ts'
import { legalDocument } from '../../src/legal/index.ts'

const repository = (path: string) => readFileSync(new URL(`../../../../${path}`, import.meta.url), 'utf8')

/** A text of the Mini App, as its customers read it. */
function appText(lang: Lang, key: string): string {
  const text = new RegExp(`^  ${key}: (["'])(.+)\\1,$`, 'm').exec(repository(`web/miniapp/src/i18n/${lang}.ts`))?.[2]
  assert.ok(text, `${lang}: the Mini App has ${key}`)
  return text
}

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
    for (const lang of langs) {
      const policy = straight(legalDocument(lang, 'privacy', { analytics: false }).sections.flatMap((section) => section.paragraphs ?? []).join('\n'))
      for (const key of ['custProfileTitle', 'forgetMe']) {
        const label = appText(lang, key)
        assert.match(policy, new RegExp(`[“«]${label}[”»]`), `${lang}: ${label}`)
      }
    }
  })

  // The Mini App's own tests hold it to these addresses (web/miniapp/src/customer/privacyPolicy.test.tsx), the platform
  // bot's tests hold the bot to them (tests/Api.Tests/Telegram/PrivacyLinkTests.cs).
  it('both have the names and the addresses that the Mini App and the platform bot link to', () => {
    const botTexts = repository('src/Domain/Platform/DefaultTemplates.cs')
    for (const lang of langs) {
      const privacy = legalDocument(lang, 'privacy', { analytics: false }).title
      const terms = legalDocument(lang, 'terms', { analytics: false }).title
      assert.equal(appText(lang, 'privacyPolicy'), privacy)
      assert.ok(botTexts.includes(`"${privacy}: {privacy}\\n${terms}: {terms}"`), `${lang}: the platform bot calls them ${privacy}, ${terms}`)
    }
    assert.deepEqual(langs.map((lang) => pagePath(lang, 'privacy')), ['/privacy/', '/ru/privacy/', '/en/privacy/'])
    assert.deepEqual(langs.map((lang) => pagePath(lang, 'terms')), ['/terms/', '/ru/terms/', '/en/terms/'])
    assert.ok(repository('deploy/caddy/Dockerfile').includes('VITE_PRIVACY_URL=${LANDING_LEGAL_OPERATOR:+$LANDING_SITE_URL/privacy/}'))
  })
})
