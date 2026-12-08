import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { alternateLinks, pagePath, pageUrl, t } from '../../src/i18n/index.ts'
import { ru } from '../../src/i18n/ru.ts'
import { uz } from '../../src/i18n/uz.ts'

const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort()

describe('landing dictionaries', () => {
  it('have the same keys in Uzbek and Russian', () => {
    assert.deepEqual(Object.keys(ru).sort(), Object.keys(uz).sort())
  })

  // Owner, 2026-12-07: no cook sells on credit; the landing promises payment tracking, not a debt book.
  it('never speak of debt or credit', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(value, /qarz|nasiya|долг|кредит/i, `${name}.${key}`)
      }
    }
  })

  it('have no empty texts', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.notEqual(value.trim(), '', `${name}.${key}`)
      }
    }
  })

  it('keep the same placeholders in both languages', () => {
    for (const key of Object.keys(uz) as (keyof typeof uz)[]) {
      assert.deepEqual(placeholders(ru[key]), placeholders(uz[key]), key)
    }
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
    const rest = (text: string) => text.replaceAll('(masalan, ofisdan)', '').replaceAll('(например, из офиса)', '')
    assert.match(uz.more2, /\(masalan, ofisdan\)/)
    assert.match(ru.more2, /\(например, из офиса\)/)
    for (const [name, dictionary] of Object.entries({ uz, ru })) {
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
  it('exist in both languages', () => {
    for (const key of keys) {
      assert.ok(uz[key].length > 0, `uz.${key}`)
      assert.ok(ru[key].length > 0, `ru.${key}`)
    }
  })

  it('have no placeholder or temporary-photo texts left from the mock', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru })) {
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
  })

  it('fills placeholders', () => {
    assert.equal(t('uz', 'heroTrialPrice', { price: '99 000' }), 'Sinov davri bepul, keyin oyiga 99 000 soʻm')
    assert.equal(t('ru', 'heroTrialPrice', { price: '99 000' }), 'Пробный период бесплатный, затем 99 000 сум в месяц')
  })
})

describe('page URLs', () => {
  it('put Uzbek at / and Russian at /ru/ (paths for links between the pages)', () => {
    assert.equal(pagePath('uz'), '/')
    assert.equal(pagePath('ru'), '/ru/')
  })

  it('are absolute on the site origin (canonical, hreflang)', () => {
    assert.equal(pageUrl('uz', 'https://oshpazim.uz'), 'https://oshpazim.uz/')
    assert.equal(pageUrl('ru', 'https://oshpazim.uz'), 'https://oshpazim.uz/ru/')
  })

  it('list hreflang uz, ru and x-default (Uzbek)', () => {
    assert.deepEqual(alternateLinks('https://oshpazim.uz'), [
      { hreflang: 'uz', href: 'https://oshpazim.uz/' },
      { hreflang: 'ru', href: 'https://oshpazim.uz/ru/' },
      { hreflang: 'x-default', href: 'https://oshpazim.uz/' },
    ])
  })
})
