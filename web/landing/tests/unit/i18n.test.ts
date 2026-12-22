import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { alternateLinks, copyrightText, langs, ogImagePaths, ogLocales, otherLangs, pagePath, pageUrl, t } from '../../src/i18n/index.ts'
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

  // Step 19 removed the team bonus, and with it the last office example: no office anywhere, no bonus.
  it('name no office and no bonus', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru, en })) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(value, /ofis|офис|office/i, `${name}.${key}`)
        assert.doesNotMatch(value, /bonus|бонус/i, `${name}.${key}`)
      }
    }
  })
})

// The hero shows these two on the page as labels on the phones; what a picture shows goes in its alt text.
describe('labels on the hero phones', () => {
  it('stay short, apart from the alt texts', () => {
    for (const [name, dictionary] of Object.entries({ uz, ru, en })) {
      for (const key of ['shotCustomer', 'shotCook'] as const) {
        assert.ok(dictionary[key].length <= 40, `${name}.${key}`)
        assert.ok(dictionary[`${key}Alt`].length > dictionary[key].length, `${name}.${key}Alt`)
      }
    }
  })
})

// The redesigned sections' texts (hero, screens, pricing, proof, sticky bar) live in the same two dictionaries.
describe('redesign texts', () => {
  const keys = [
    'heroTitle', 'heroCta', 'heroNoFee', 'heroNoApp', 'shotCustomer', 'shotCook', 'foodTitle', 'baTitle', 'howTitle',
    'momentsTitle', 'm1Title', 'm2Title', 'm3Title', 'featuresTitle', 'f1Title', 'f8Text', 'priceTitle', 'priceFree', 'trustTitle', 'trust3Text',
    'proofTitle', 'faqMoneyQ', 'stickyCta', 'stickyNote', 'stickyPrice', 'langLabel',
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
    assert.equal(pageUrl('uz', 'https://preppa.uz'), 'https://preppa.uz/')
    assert.equal(pageUrl('ru', 'https://preppa.uz'), 'https://preppa.uz/ru/')
    assert.equal(pageUrl('en', 'https://preppa.uz'), 'https://preppa.uz/en/')
  })

  it('list hreflang uz, ru, en and x-default (Uzbek)', () => {
    assert.deepEqual(alternateLinks('https://preppa.uz'), [
      { hreflang: 'uz', href: 'https://preppa.uz/' },
      { hreflang: 'ru', href: 'https://preppa.uz/ru/' },
      { hreflang: 'en', href: 'https://preppa.uz/en/' },
      { hreflang: 'x-default', href: 'https://preppa.uz/' },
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

// Each claim is checked against what the platform does (SPEC): wording that was once wrong must not come back.
describe('claims on the page', () => {
  const all = Object.entries({ uz, ru, en })

  it('speaks of customers ordering, never of staff', () => {
    for (const [name, dictionary] of all) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(value, /xodim|сотрудник|\bstaff\b|employee/i, `${name}.${key}`)
      }
    }
  })

  // The cook creates the bot with one button in Telegram and owns it; Preppa sets it up by itself, at once.
  it('does not say that Preppa creates the bot or that someone prepares it for a day', () => {
    for (const [name, dictionary] of all) {
      for (const [key, value] of Object.entries(dictionary)) {
        assert.doesNotMatch(value, /biz yaratib|создадим|подготовим|we create|have your bot ready|bir kunda|бота за день|in a day/i, `${name}.${key}`)
      }
    }
    assert.match(uz.faqBotA, /oʻzingiz yaratasiz/)
    assert.match(ru.faqBotA, /создаёте бота сами/)
    assert.match(en.faqBotA, /You create it/)
  })

  // Ordering takes three steps and confirming a card receipt asks twice.
  it('does not promise an order or a receipt confirmation in fewer taps than the app needs', () => {
    for (const [name, dictionary] of all) {
      for (const key of ['metaDescription', 'm2Title', 'f7Text'] as const) {
        assert.doesNotMatch(dictionary[key], /bir bosishda|ikki bosishda|одним нажатием|в два нажатия|one tap|two taps/i, `${name}.${key}`)
      }
    }
  })

  // The database is in Uzbekistan; its encrypted backups are also in Cloudflare R2.
  it('says where the encrypted backups are kept', () => {
    for (const [name, dictionary] of all) assert.match(dictionary.trust3Text, /Cloudflare.*R2/, name)
  })
})

describe('copyright line', () => {
  // Tashkent is UTC+5: 31 December 19:00 UTC is already the next year there.
  it('takes the year in Tashkent from the build time', () => {
    assert.equal(copyrightText('uz', new Date('2026-12-31T18:59:59Z')), '© 2026 Preppa · Toshkent')
    assert.equal(copyrightText('uz', new Date('2026-12-31T19:00:00Z')), '© 2027 Preppa · Toshkent')
    assert.equal(copyrightText('ru', new Date('2030-06-01T00:00:00Z')), '© 2030 Preppa · Ташкент')
    assert.equal(copyrightText('en', new Date('2030-06-01T00:00:00Z')), '© 2030 Preppa · Tashkent')
  })
})
