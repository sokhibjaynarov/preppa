import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { LandingConfigError, PAYMENT_APPS, PRICE_PHRASES, formatPrice, parseLandingConfig, payAnswer, priceAnswer, priceText } from '../../src/lib/landing-config.ts'
import { t } from '../../src/i18n/index.ts'

const base = { PUBLIC_PLATFORM_BOT_USERNAME: 'preppa_test_bot', PUBLIC_SITE_URL: 'https://preppa.uz' }

describe('PUBLIC_PLATFORM_BOT_USERNAME', () => {
  it('builds the CTA link with src_landing', () => {
    const config = parseLandingConfig(base)
    assert.equal(config.ctaUrl, 'https://t.me/preppa_test_bot?start=src_landing')
    assert.equal(config.botUsername, 'preppa_test_bot')
  })

  it('drops a leading @', () => {
    assert.equal(parseLandingConfig({ ...base, PUBLIC_PLATFORM_BOT_USERNAME: '@preppa_bot' }).botUsername, 'preppa_bot')
  })

  it('fails when missing or empty', () => {
    assert.throws(() => parseLandingConfig({ PUBLIC_SITE_URL: base.PUBLIC_SITE_URL }), LandingConfigError)
    assert.throws(() => parseLandingConfig({ ...base, PUBLIC_PLATFORM_BOT_USERNAME: '  ' }), /PUBLIC_PLATFORM_BOT_USERNAME is required/)
  })

  it('fails when it is not a Telegram username', () => {
    for (const bad of ['abcd', 'has space', 'bad-name', 'a'.repeat(33), 'bot?start=x']) {
      assert.throws(() => parseLandingConfig({ ...base, PUBLIC_PLATFORM_BOT_USERNAME: bad }), LandingConfigError, bad)
    }
  })
})

describe('FAQ price answer', () => {
  it('has no price sentence when PUBLIC_PRICE_MONTHLY is empty', () => {
    const config = parseLandingConfig({ ...base, PUBLIC_PRICE_MONTHLY: '' })
    assert.equal(config.priceMonthly, null)
    assert.equal(priceAnswer(config.priceMonthly, 'uz'), 'Sinov davri bepul.')
    assert.equal(priceAnswer(parseLandingConfig(base).priceMonthly, 'uz'), 'Sinov davri bepul.')
    assert.equal(priceAnswer(config.priceMonthly, 'ru'), 'Пробный период бесплатный.')
  })

  it('adds the monthly price when set', () => {
    const config = parseLandingConfig({ ...base, PUBLIC_PRICE_MONTHLY: ' 99 000 ' })
    assert.equal(priceAnswer(config.priceMonthly, 'uz'), 'Sinov davri bepul. Keyin oyiga 99 000 soʻm.')
  })

  it('gives every page the same price from the one config', () => {
    const config = parseLandingConfig({ ...base, PUBLIC_PRICE_MONTHLY: '99 000' })
    assert.equal(priceAnswer(config.priceMonthly, 'ru'), 'Пробный период бесплатный. Затем 99 000 сум в месяц.')
    assert.equal(priceAnswer(config.priceMonthly, 'en'), 'The trial is free. After that, 99,000 UZS a month.')
    assert.equal(priceAnswer(null, 'en'), 'The trial is free.')
  })
})

describe('footer contacts', () => {
  it('are hidden when empty', () => {
    const config = parseLandingConfig({ ...base, PUBLIC_CONTACT_PHONE: '', PUBLIC_CONTACT_TELEGRAM: '' })
    assert.equal(config.phone, null)
    assert.equal(config.telegram, null)
  })

  it('strip spaces from the tel: link and @ from the username', () => {
    const config = parseLandingConfig({
      ...base,
      PUBLIC_CONTACT_PHONE: '+998 90 123 45 67',
      PUBLIC_CONTACT_TELEGRAM: '@preppa_support',
    })
    assert.deepEqual(config.phone, { href: 'tel:+998901234567', label: '+998 90 123 45 67' })
    assert.deepEqual(config.telegram, { href: 'https://t.me/preppa_support', label: '@preppa_support' })
  })
})

describe('optional analytics', () => {
  it('is null when empty', () => {
    assert.equal(parseLandingConfig(base).cfAnalyticsToken, null)
  })
})

// Canonical, hreflang and og:image must be absolute (Google ignores a relative hreflang), so the build needs the origin.
describe('PUBLIC_SITE_URL', () => {
  it('fails when missing or empty', () => {
    assert.throws(() => parseLandingConfig({ PUBLIC_PLATFORM_BOT_USERNAME: 'preppa_test_bot' }), /PUBLIC_SITE_URL is required/)
    assert.throws(() => parseLandingConfig({ ...base, PUBLIC_SITE_URL: '  ' }), /PUBLIC_SITE_URL is required/)
  })

  it('fails when it is not an absolute http(s) URL', () => {
    for (const bad of ['not a url', 'preppa.uz', '/ru/', 'ftp://preppa.uz', 'javascript:alert(1)']) {
      assert.throws(() => parseLandingConfig({ ...base, PUBLIC_SITE_URL: bad }), LandingConfigError, bad)
    }
  })

  it('is normalised to its origin', () => {
    assert.equal(parseLandingConfig({ ...base, PUBLIC_SITE_URL: 'https://preppa.uz/' }).siteUrl, 'https://preppa.uz')
    assert.equal(parseLandingConfig({ ...base, PUBLIC_SITE_URL: ' https://preppa.uz/ru/?x=1 ' }).siteUrl, 'https://preppa.uz')
    assert.equal(parseLandingConfig({ ...base, PUBLIC_SITE_URL: 'http://localhost:4321' }).siteUrl, 'http://localhost:4321')
  })
})

// One price in the config, used by the hero, the sticky bar and the FAQ. Unset: the price phrase is gone.
describe('price phrases', () => {
  const phrases = Object.keys(PRICE_PHRASES) as (keyof typeof PRICE_PHRASES)[]

  it('show the price, once, in every language when it is set (English groups it with commas)', () => {
    for (const lang of ['uz', 'ru', 'en'] as const) {
      for (const phrase of phrases) {
        const text = priceText('99 000', phrase, lang)
        const shown = lang === 'en' ? '99,000' : '99 000'
        assert.equal(text.split(shown).length - 1, 1, `${lang} ${phrase}: ${text}`)
        assert.doesNotMatch(text, /\{|XX|undefined|null/, `${lang} ${phrase}: ${text}`)
      }
    }
  })

  it('leave no price, placeholder or dangling separator when it is not set', () => {
    for (const lang of ['uz', 'ru', 'en'] as const) {
      for (const phrase of phrases) {
        const text = priceText(null, phrase, lang)
        assert.notEqual(text.trim(), '', `${lang} ${phrase}`)
        assert.doesNotMatch(text, /\d|\{|XX|undefined|null|soʻm|сум|UZS/, `${lang} ${phrase}: ${text}`)
        assert.doesNotMatch(text, /[,;:·—–-]\s*$/, `${lang} ${phrase} ends with a separator: ${text}`)
        assert.doesNotMatch(text, /\s{2,}|\s[,.]/, `${lang} ${phrase} has a stray space: ${text}`)
      }
    }
  })

  it('keep the price placeholder only in the priced text of each pair', () => {
    for (const [free, priced] of Object.values(PRICE_PHRASES)) {
      for (const lang of ['uz', 'ru', 'en'] as const) {
        assert.doesNotMatch(t(lang, free), /\{price\}/, `${lang}.${free}`)
        assert.match(t(lang, priced), /\{price\}/, `${lang}.${priced}`)
      }
    }
  })

  it('are the same as the FAQ answer for the FAQ phrase', () => {
    assert.equal(priceText('99 000', 'faq', 'uz'), priceAnswer('99 000', 'uz'))
    assert.equal(priceText(null, 'faq', 'ru'), priceAnswer(null, 'ru'))
  })
})

describe('formatPrice', () => {
  it('keeps the price as given on the Uzbek and Russian pages', () => {
    assert.equal(formatPrice('99 000', 'uz'), '99 000')
    assert.equal(formatPrice('99 000', 'ru'), '99 000')
  })

  it('groups a whole number the en-US way on the English page', () => {
    assert.equal(formatPrice('99 000', 'en'), '99,000')
    assert.equal(formatPrice('150000', 'en'), '150,000')
    assert.equal(formatPrice('1\u00a0250\u00a0000', 'en'), '1,250,000')
  })

  it('leaves anything that is not a plain whole number as it is', () => {
    assert.equal(formatPrice('99 000 dan', 'en'), '99 000 dan')
  })
})

// Step 19c: the apps a cook can pay the monthly invoice with (WLCM). Off unless PUBLIC_PAYMENT_APPS lists them.
describe('PUBLIC_PAYMENT_APPS', () => {
  const apps = (value: string | undefined) => parseLandingConfig({ ...base, PUBLIC_PAYMENT_APPS: value }).paymentApps

  it('is an empty list when unset or empty', () => {
    assert.deepEqual(parseLandingConfig(base).paymentApps, [])
    assert.deepEqual(apps(''), [])
    assert.deepEqual(apps('  '), [])
  })

  it('reads the names in the given order, trimmed and lower-cased, with their labels', () => {
    assert.deepEqual(apps(' click , payme '), [
      { id: 'click', label: 'Click' },
      { id: 'payme', label: 'Payme' },
    ])
    assert.deepEqual(apps('Alif,UZUM,payme').map((app) => app.id), ['alif', 'uzum', 'payme'])
  })

  it('keeps a repeated name once', () => {
    assert.deepEqual(apps('click,payme,click').map((app) => app.id), ['click', 'payme'])
  })

  it('fails on an unknown name and names it', () => {
    assert.throws(() => apps('click,foo'), LandingConfigError)
    assert.throws(() => apps('click,foo'), /"foo"/)
    assert.throws(() => apps('click,,payme'), /PUBLIC_PAYMENT_APPS/)
    // Paylov is not shown on the landing (owner 2026-12-18), even though WLCM pays through it.
    assert.throws(() => apps('click,paylov'), /"paylov"/)
  })

  it('knows only the apps WLCM pays through and Preppa offers', () => {
    assert.deepEqual([...PAYMENT_APPS], ['click', 'payme', 'uzum', 'alif'])
  })

  it('lists the apps in the FAQ answer of every language', () => {
    const list = apps('click,payme')
    assert.equal(payAnswer(list, 'uz'), 'Hisob-faktura har oy botga keladi. Uni Click, Payme ilovasi yoki karta orqali toʻlaysiz.')
    assert.equal(payAnswer(list, 'ru'), 'Счёт приходит в бот каждый месяц. Оплатить можно через Click, Payme или картой.')
    assert.equal(payAnswer(list, 'en'), 'The invoice comes to the bot every month. Pay it with Click, Payme or by card.')
  })
})

// The privacy policy and the terms are drafts until the owner publishes them: no operator, no documents.
describe('PUBLIC_LEGAL_OPERATOR', () => {
  const legal = {
    ...base,
    PUBLIC_LEGAL_OPERATOR: ' "Preppa" MChJ ',
    PUBLIC_LEGAL_TIN: '123456789',
    PUBLIC_LEGAL_ADDRESS: 'Toshkent sh., Namuna koʻchasi, 1',
    PUBLIC_CONTACT_TELEGRAM: 'preppa_support',
  }

  it('publishes nothing when unset, whatever else is set', () => {
    assert.equal(parseLandingConfig(base).legal, null)
    assert.equal(parseLandingConfig({ ...legal, PUBLIC_LEGAL_OPERATOR: '  ' }).legal, null)
  })

  it('reads the operator with a STIR or a PINFL and the address', () => {
    assert.deepEqual(parseLandingConfig(legal).legal, {
      operator: '"Preppa" MChJ',
      tin: '123456789',
      address: 'Toshkent sh., Namuna koʻchasi, 1',
    })
    assert.equal(parseLandingConfig({ ...legal, PUBLIC_LEGAL_TIN: '12345678901234' }).legal?.tin, '12345678901234')
    assert.ok(parseLandingConfig({ ...legal, PUBLIC_CONTACT_TELEGRAM: '', PUBLIC_CONTACT_PHONE: '+998 90 123 45 67' }).legal)
  })

  it('fails without the number, the address or a contact, naming what is missing', () => {
    const fails = (change: Record<string, string>, message: RegExp) =>
      assert.throws(() => parseLandingConfig({ ...legal, ...change }), message, JSON.stringify(change))
    fails({ PUBLIC_LEGAL_TIN: '' }, /PUBLIC_LEGAL_TIN/)
    for (const bad of ['12345678', '1234567890', '1234567890123', '12345678a']) fails({ PUBLIC_LEGAL_TIN: bad }, /PUBLIC_LEGAL_TIN/)
    fails({ PUBLIC_LEGAL_ADDRESS: '  ' }, /PUBLIC_LEGAL_ADDRESS/)
    fails({ PUBLIC_CONTACT_TELEGRAM: '' }, /PUBLIC_CONTACT_PHONE or PUBLIC_CONTACT_TELEGRAM/)
  })
})
