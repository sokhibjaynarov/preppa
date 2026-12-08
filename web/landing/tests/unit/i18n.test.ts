import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { alternateLinks, langs, ogImagePaths, ogLocales, otherLangs, pagePath, pageUrl, t } from '../../src/i18n/index.ts'
import { en } from '../../src/i18n/en.ts'
import { ru } from '../../src/i18n/ru.ts'
import { uz } from '../../src/i18n/uz.ts'

const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort()

describe('landing dictionaries', () => {
  it('have the same keys in Uzbek, Russian and English', () => {
    assert.deepEqual(Object.keys(ru).sort(), Object.keys(uz).sort())
    assert.deepEqual(Object.keys(en).sort(), Object.keys(uz).sort())
  })

  // Owner, 2026-12-07: no cook sells on credit; the landing promises payment tracking, not a debt book.
  it('never speak of debt or credit', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru, en })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(value, /qarz|nasiya|долг|кредит|debt|credit|loan|owe/i, `${name}.${key}`)
      }
    }
  })

  it('have no empty texts', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru, en })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.notEqual(value.trim(), '', `${name}.${key}`)
      }
    }
  })

  it('keep the same placeholders in every language', () => {
    for (const key of Object.keys(uz) as (keyof typeof uz)[]) {
      assert.deepEqual(placeholders(ru[key]), placeholders(uz[key]), key)
      assert.deepEqual(placeholders(en[key]), placeholders(uz[key]), key)
    }
  })

  // Step 18: English money is UZS (the Mini App's English `sum`), with no Uzbek or Cyrillic letters left.
  it('write English with UZS and without Uzbek or Russian letters', () => {
    for (const [key, value] of Object.entries(en)) {
      if (key === 'langLabel') continue
      assert.doesNotMatch(value, /ʻ|[\u0400-\u04ff]|soʻm|so'm|\bsum\b/i, key)
    }
    assert.match(en.pricePer, /^UZS \/ month$/)
    assert.match(en.heroTrialPrice, /\{price\} UZS/)
  })

  it('write Russian without Uzbek letters', () => {
    for (const [key, value] of Object.entries(ru)) {
      assert.doesNotMatch(value, /ʻ|[og][‘’']/i, key)
    }
  })

  // Decision 22: the Mini App's Russian terms (web/miniapp/src/i18n/ru.ts).
  it('use the Mini App terms in Russian', () => {
    assert.match(ru.step1Text, /конец приёма/) // Mini App `deadline`: «Конец приёма»
    for (const [key, value] of Object.entries(ru)) {
      assert.doesNotMatch(value, /в одно нажатие/, key) // Mini App: «одним нажатием»
      assert.doesNotMatch(value, /время приёма/i, key) // Mini App: «Конец приёма»
      assert.doesNotMatch(value, /баланс/i, key) // no customer credit: a balance is only a debt
    }
  })

  // SPEC "Landing page": the office is only the team bonus example, nowhere else.
  it('name the office only as the team bonus example', () => {
    const office = /ofis|офис|office/i
    const rest = (text: string) =>
      text.replaceAll('(masalan, ofisdan)', '').replaceAll('(например, из офиса)', '').replaceAll('(an office, for example)', '')
    assert.match(uz.more2, /\(masalan, ofisdan\)/)
    assert.match(ru.more2, /\(например, из офиса\)/)
    assert.match(en.more2, /\(an office, for example\)/)
    for (const [name, dictionary] of Object.entries({ uz, ru, en })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(rest(value), office, `${name}.${key}`)
      }
    }
  })
})

// The redesigned sections' texts (hero, screens, pricing, proof, sticky bar) live in the same two dictionaries.
describe('redesign texts', () => {
  const keys = [
    'heroTitle', 'heroCta', 'heroNoFee', 'heroNoApp', 'shotCustomer', 'shotCook', 'foodTitle', 'baTitle', 'howTitle',
    'momentsTitle', 'm1Title', 'm2Title', 'm3Title', 'moreTitle', 'priceTitle', 'priceFree', 'moneyTitle',
    'proofTitle', 'faqMoneyQ', 'stickyCta', 'stickyNote', 'stickyNotePrice', 'langLabel',
  ] as const
  it('exist in every language', () => {
    for (const key of keys) {
      assert.ok(uz[key].length > 0, `uz.${key}`)
      assert.ok(ru[key].length > 0, `ru.${key}`)
      assert.ok(en[key].length > 0, `en.${key}`)
    }
  })

  it('have no placeholder or temporary-photo texts left from the mock', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru, en })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(value, /XX|Pexels|vaqtinchalik|Joy band|Место занято|pilot/i, `${name}.${key}`)
      }
    }
  })
})

describe('t', () => {
  it('reads the text of the page language', () => {
    assert.equal(t('uz', 'faqPriceQ'), 'Narxi qancha?')
    assert.equal(t('ru', 'faqPriceQ'), 'Сколько стоит?')
    assert.equal(t('en', 'faqPriceQ'), 'How much does it cost?')
  })

  it('fills placeholders', () => {
    assert.equal(t('uz', 'heroTrialPrice', { price: '99 000' }), 'Sinov davri bepul, keyin oyiga 99 000 soʻm')
    assert.equal(t('ru', 'heroTrialPrice', { price: '99 000' }), 'Пробный период бесплатный, затем 99 000 сум в месяц')
    assert.equal(t('en', 'heroTrialPrice', { price: '99,000' }), 'Free trial, then 99,000 UZS a month')
  })
})

describe('page URLs', () => {
  it('put Uzbek at /, Russian at /ru/ and English at /en/ (paths for links between the pages)', () => {
    assert.deepEqual(langs, ['uz', 'ru', 'en'])
    assert.equal(pagePath('uz'), '/')
    assert.equal(pagePath('ru'), '/ru/')
    assert.equal(pagePath('en'), '/en/')
  })

  it('are absolute on the site origin (canonical, hreflang)', () => {
    assert.equal(pageUrl('uz', 'https://oshpazim.uz'), 'https://oshpazim.uz/')
    assert.equal(pageUrl('ru', 'https://oshpazim.uz'), 'https://oshpazim.uz/ru/')
    assert.equal(pageUrl('en', 'https://oshpazim.uz'), 'https://oshpazim.uz/en/')
  })

  it('list hreflang uz, ru, en and x-default (Uzbek)', () => {
    assert.deepEqual(alternateLinks('https://oshpazim.uz'), [
      { hreflang: 'uz', href: 'https://oshpazim.uz/' },
      { hreflang: 'ru', href: 'https://oshpazim.uz/ru/' },
      { hreflang: 'en', href: 'https://oshpazim.uz/en/' },
      { hreflang: 'x-default', href: 'https://oshpazim.uz/' },
    ])
  })

  it('give each page its OG locale and image, and the other two languages to switch to', () => {
    assert.deepEqual(ogLocales, { uz: 'uz_UZ', ru: 'ru_RU', en: 'en_US' })
    assert.deepEqual(ogImagePaths, { uz: '/og.png', ru: '/og-ru.png', en: '/og-en.png' })
    assert.deepEqual(otherLangs('uz'), ['ru', 'en'])
    assert.deepEqual(otherLangs('ru'), ['uz', 'en'])
    assert.deepEqual(otherLangs('en'), ['uz', 'ru'])
  })
})
