import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { after, before, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

// Step 19c: builds the site with and without PUBLIC_PAYMENT_APPS and reads the HTML. With it the pricing card shows
// the apps' logos and the FAQ says how the subscription is paid, on every page; without it neither is there.
const root = fileURLToPath(new URL('../../', import.meta.url))
const out = mkdtempSync(join(tmpdir(), 'landing-pay-'))

type Pages = Record<'uz' | 'ru' | 'en', string>

function build(name: string, apps: string): Pages {
  const outDir = join(out, name)
  execFileSync('npx', ['astro', 'build', '--outDir', outDir], {
    cwd: root,
    stdio: 'pipe',
    shell: process.platform === 'win32',
    env: {
      ...process.env,
      PUBLIC_PLATFORM_BOT_USERNAME: 'preppa_pay_bot',
      PUBLIC_SITE_URL: 'https://preppa.example',
      PUBLIC_PAYMENT_APPS: apps,
    },
  })
  return {
    uz: readFileSync(join(outDir, 'index.html'), 'utf8'),
    ru: readFileSync(join(outDir, 'ru', 'index.html'), 'utf8'),
    en: readFileSync(join(outDir, 'en', 'index.html'), 'utf8'),
  }
}

const markup = (html: string) => html.replace(/<script[\s\S]*?<\/script>|<style[\s\S]*?<\/style>/g, '')
const text = (html: string) => markup(html).replace(/<[^>]+>/g, '\n')

const titles = { uz: 'Obunani toʻlash:', ru: 'Оплата подписки:', en: 'Pay for the subscription with:' }
const questions = { uz: 'Obunani qanday toʻlayman?', ru: 'Как оплатить подписку?', en: 'How do I pay for the subscription?' }

let withApps: Pages
let withoutApps: Pages

before(() => {
  withApps = build('with-apps', 'click,payme')
  withoutApps = build('without-apps', '')
})
after(() => rmSync(out, { recursive: true, force: true }))

describe('PUBLIC_PAYMENT_APPS is set', () => {
  it('shows the logos in the pricing card and the question in the FAQ, on every page', () => {
    for (const lang of ['uz', 'ru', 'en'] as const) {
      const html = markup(withApps[lang])
      const card = html.slice(html.indexOf('id="narx"'), html.indexOf('</section>', html.indexOf('id="narx"')))
      assert.match(card, /<img[^>]*src="\/pay\/click\.svg"[^>]*alt="Click"|<img[^>]*alt="Click"[^>]*src="\/pay\/click\.svg"/, `${lang}: Click`)
      assert.match(card, /<img[^>]*src="\/pay\/payme\.svg"[^>]*alt="Payme"|<img[^>]*alt="Payme"[^>]*src="\/pay\/payme\.svg"/, `${lang}: Payme`)
      assert.doesNotMatch(card, /\/pay\/(uzum|alif|paylov)\.svg/, `${lang}: only the listed apps`)
      assert.ok(text(card).includes(titles[lang]), `${lang}: title`)
      assert.ok(text(html).includes(questions[lang]), `${lang}: FAQ question`)
    }
    assert.ok(text(withApps.uz).includes('Uni Click, Payme ilovasi yoki karta orqali toʻlaysiz.'))
  })
})

describe('PUBLIC_PAYMENT_APPS is not set', () => {
  it('has no logo, title or FAQ question about paying the subscription', () => {
    for (const lang of ['uz', 'ru', 'en'] as const) {
      const html = markup(withoutApps[lang])
      assert.doesNotMatch(html, /\/pay\/|class="pay/, lang)
      assert.ok(!text(html).includes(titles[lang]), `${lang}: title`)
      assert.ok(!text(html).includes(questions[lang]), `${lang}: FAQ question`)
    }
  })
})
