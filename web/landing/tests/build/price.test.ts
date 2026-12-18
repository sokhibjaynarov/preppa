import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { after, before, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

// Builds the site twice, with and without PUBLIC_PRICE_MONTHLY, and reads the HTML.
// The price comes only from that variable: with it the hero, the pricing card, the sticky bar
// and the FAQ show it; without it every price phrase is gone, with no placeholder left behind.
const PRICE = '123 456'
const EN_PRICE = '123,456'
const root = fileURLToPath(new URL('../../', import.meta.url))
const out = mkdtempSync(join(tmpdir(), 'landing-price-'))

type Pages = Record<'uz' | 'ru' | 'en', string>

function build(name: string, price: string): Pages {
  const outDir = join(out, name)
  execFileSync('npx', ['astro', 'build', '--outDir', outDir], {
    cwd: root,
    stdio: 'pipe',
    shell: process.platform === 'win32',
    env: {
      ...process.env,
      PUBLIC_PLATFORM_BOT_USERNAME: 'preppa_price_bot',
      PUBLIC_SITE_URL: 'https://preppa.example',
      PUBLIC_PRICE_MONTHLY: price,
    },
  })
  return {
    uz: readFileSync(join(outDir, 'index.html'), 'utf8'),
    ru: readFileSync(join(outDir, 'ru', 'index.html'), 'utf8'),
    en: readFileSync(join(outDir, 'en', 'index.html'), 'utf8'),
  }
}

const count = (text: string, part: string) => text.split(part).length - 1
const markup = (html: string) => html.replace(/<script[\s\S]*?<\/script>|<style[\s\S]*?<\/style>/g, '')
const text = (html: string) => markup(html).replace(/<[^>]+>/g, '\n')

let withPrice: Pages
let withoutPrice: Pages

before(() => {
  withPrice = build('with-price', PRICE)
  withoutPrice = build('without-price', '')
})
after(() => rmSync(out, { recursive: true, force: true }))

describe('PUBLIC_PRICE_MONTHLY is set', () => {
  it('shows the price in the hero, the pricing card, the sticky bar and the FAQ, on every page', () => {
    for (const lang of ['uz', 'ru', 'en'] as const) {
      const html = withPrice[lang]
      // English groups the amount the en-US way (formatPrice): 123,456
      const shown = lang === 'en' ? EN_PRICE : PRICE
      assert.equal(count(html, shown), 4, lang)
      assert.match(html, new RegExp(`<p class="price[^"]*"[^>]*><span[^>]*>${shown}</span>`), `${lang}: pricing card`)
    }
    assert.equal(count(withPrice.en, PRICE), 0, 'en: no Uzbek-style amount')
    assert.match(text(withPrice.en), /Monthly/)
    assert.match(text(withPrice.en), new RegExp(`Free trial, then ${EN_PRICE} UZS a month`))
    assert.match(text(withPrice.en), /UZS \/ month/)
    assert.match(text(withPrice.uz), /Oylik toʻlov/)
    assert.match(text(withPrice.ru), /Ежемесячно/)
    assert.match(text(withPrice.uz), new RegExp(`Sinov davri bepul, keyin oyiga ${PRICE} soʻm`))
    assert.match(text(withPrice.ru), new RegExp(`Пробный период бесплатный, затем ${PRICE} сум в месяц`))
  })
})

describe('PUBLIC_PRICE_MONTHLY is not set', () => {
  it('has no number, "so\u02BBm" or "сум" price anywhere in the pricing, hero, sticky bar or FAQ', () => {
    for (const lang of ['uz', 'ru', 'en'] as const) {
      const html = withoutPrice[lang]
      assert.doesNotMatch(html, /class="price[ "]/, `${lang}: pricing card amount`)
      assert.doesNotMatch(html, /\{price\}|XX|undefined|NaN/, lang)
      assert.doesNotMatch(text(html), /\d\s*(soʻm|сум|UZS)|(soʻm|сум|UZS)\s*\/\s*(oy|мес|month)/i, lang)
      assert.doesNotMatch(text(html), /oyiga|в месяц|\/мес|a month|\/month/, lang)
      assert.doesNotMatch(text(html), /Oylik toʻlov|Ежемесячно|Monthly/, `${lang}: "monthly" label without an amount`)
      assert.doesNotMatch(text(html), /\d{2,3}[\s\u00a0,]\d{3}/, `${lang}: no amount written in the text`)
    }
  })

  it('keeps the trial text with no dangling separator', () => {
    const uz = text(withoutPrice.uz).split('\n').map((line) => line.trim()).filter(Boolean)
    const ru = text(withoutPrice.ru).split('\n').map((line) => line.trim()).filter(Boolean)
    const en = text(withoutPrice.en).split('\n').map((line) => line.trim()).filter(Boolean)
    assert.ok(uz.includes('Sinov davri bepul'), 'uz hero, sticky bar and pricing card')
    assert.ok(uz.includes('Sinov davri bepul.'), 'uz FAQ')
    assert.ok(ru.includes('Пробный период бесплатный'), 'ru hero, sticky bar and pricing card')
    assert.ok(ru.includes('Пробный период бесплатный.'), 'ru FAQ')
    assert.ok(en.includes('Free trial'), 'en hero, sticky bar and pricing card')
    assert.ok(en.includes('The trial is free.'), 'en FAQ')
    for (const line of [...uz, ...ru, ...en]) assert.doesNotMatch(line, /[,·]$/, line)
  })
})

describe('proof section and photo credits', () => {
  it('has no proof section, placeholder or "temporary photos" note on the public page', () => {
    for (const html of [...Object.values(withPrice), ...Object.values(withoutPrice)]) {
      assert.doesNotMatch(markup(html), /id="oshpazlar"|id="proof-title"|proof-wrap|Joy band|Место занято|Pexels|vaqtinchalik/i)
    }
  })
})
