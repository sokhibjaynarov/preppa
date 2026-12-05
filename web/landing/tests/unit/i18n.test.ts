import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { alternateLinks, pageUrl, t } from '../../src/i18n/index.ts'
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
  it('put Uzbek at / and Russian at /ru/, relative without a site URL', () => {
    assert.equal(pageUrl('uz', null), '/')
    assert.equal(pageUrl('ru', null), '/ru/')
  })

  it('are absolute with a site URL', () => {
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
