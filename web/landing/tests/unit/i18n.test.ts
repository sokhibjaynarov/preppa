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
    assert.equal(ru.featureDeadlineTitle, 'Конец приёма и лимит порций') // Mini App `deadline`: «Конец приёма»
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
    assert.match(uz.featureBonusText, /\(masalan, ofisdan\)/)
    assert.match(ru.featureBonusText, /\(например, из офиса\)/)
    for (const [name, dictionary] of Object.entries({ uz, ru })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(rest(value), office, `${name}.${key}`)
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
    assert.equal(t('uz', 'stepLabel', { n: '2' }), '2-qadam: ')
    assert.equal(t('ru', 'stepLabel', { n: '2' }), 'Шаг 2: ')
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
