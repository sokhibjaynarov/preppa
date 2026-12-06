import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { after, before, describe, it } from 'node:test'

// Builds the site twice, with and without PUBLIC_PRICE_MONTHLY, and reads the HTML.
// The price comes only from that variable: with it the hero, the pricing card, the sticky bar
// and the FAQ show it; without it every price phrase is gone, with no placeholder left behind.
const PRICE = '123 456'
const root = new URL('../../', import.meta.url).pathname
const out = mkdtempSync(join(tmpdir(), 'landing-price-'))

function build(name: string, price: string): Record<'uz' | 'ru', string> {
  const outDir = join(out, name)
  execFileSync('npx', ['astro', 'build', '--outDir', outDir], {
    cwd: root,
    stdio: 'pipe',
    env: {
      ...process.env,
      PUBLIC_PLATFORM_BOT_USERNAME: 'oshpazim_price_bot',
      PUBLIC_SITE_URL: 'https://oshpazim.example',
      PUBLIC_PRICE_MONTHLY: price,
    },
  })
  return { uz: readFileSync(join(outDir, 'index.html'), 'utf8'), ru: readFileSync(join(outDir, 'ru', 'index.html'), 'utf8') }
}

const count = (text: string, part: string) => text.split(part).length - 1
const markup = (html: string) => html.replace(/<script[\s\S]*?<\/script>|<style[\s\S]*?<\/style>/g, '')
const text = (html: string) => markup(html).replace(/<[^>]+>/g, '\n')

let withPrice: Record<'uz' | 'ru', string>
let withoutPrice: Record<'uz' | 'ru', string>

before(() => {
  withPrice = build('with-price', PRICE)
  withoutPrice = build('without-price', '')
})
after(() => rmSync(out, { recursive: true, force: true }))

describe('PUBLIC_PRICE_MONTHLY is set', () => {
  it('shows the price in the hero, the pricing card, the sticky bar and the FAQ, on both pages', () => {
    for (const lang of ['uz', 'ru'] as const) {
      const html = withPrice[lang]
      assert.equal(count(html, PRICE), 4, lang)
      assert.match(html, new RegExp(`<p class="price[^"]*"[^>]*><span[^>]*>${PRICE}</span>`), `${lang}: pricing card`)
    }
    assert.match(text(withPrice.uz), /Oylik toʻlov/)
    assert.match(text(withPrice.ru), /Ежемесячно/)
    assert.match(text(withPrice.uz), new RegExp(`Sinov davri bepul, keyin oyiga ${PRICE} soʻm`))
    assert.match(text(withPrice.ru), new RegExp(`Пробный период бесплатный, затем ${PRICE} сум в месяц`))
  })
})

describe('PUBLIC_PRICE_MONTHLY is not set', () => {
  it('has no number, "so\u02BBm" or "сум" price anywhere in the pricing, hero, sticky bar or FAQ', () => {
    for (const lang of ['uz', 'ru'] as const) {
      const html = withoutPrice[lang]
      assert.doesNotMatch(html, /class="price[ "]/, `${lang}: pricing card amount`)
      assert.doesNotMatch(html, /\{price\}|XX|undefined|NaN/, lang)
      assert.doesNotMatch(text(html), /\d\s*(soʻm|сум)|(soʻm|сум)\s*\/\s*(oy|мес)/i, lang)
      assert.doesNotMatch(text(html), /oyiga|в месяц|\/мес/, lang)
      assert.doesNotMatch(text(html), /Oylik toʻlov|Ежемесячно/, `${lang}: "monthly" label without an amount`)
      assert.doesNotMatch(text(html), /\d{2,3}[\s\u00a0]\d{3}/, `${lang}: no amount written in the text`)
    }
  })

  it('keeps the trial text with no dangling separator', () => {
    const uz = text(withoutPrice.uz).split('\n').map((line) => line.trim()).filter(Boolean)
    const ru = text(withoutPrice.ru).split('\n').map((line) => line.trim()).filter(Boolean)
    assert.ok(uz.includes('Sinov davri bepul'), 'uz hero, sticky bar and pricing card')
    assert.ok(uz.includes('Sinov davri bepul.'), 'uz FAQ')
    assert.ok(ru.includes('Пробный период бесплатный'), 'ru hero, sticky bar and pricing card')
    assert.ok(ru.includes('Пробный период бесплатный.'), 'ru FAQ')
    for (const line of [...uz, ...ru]) assert.doesNotMatch(line, /[,·]$/, line)
  })
})

describe('proof section and photo credits', () => {
  it('has no proof section, placeholder or "temporary photos" note on the public page', () => {
    for (const html of [...Object.values(withPrice), ...Object.values(withoutPrice)]) {
      assert.doesNotMatch(markup(html), /id="oshpazlar"|id="proof-title"|proof-wrap|Joy band|Место занято|Pexels|vaqtinchalik/i)
    }
  })
})
