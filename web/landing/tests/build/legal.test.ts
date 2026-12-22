import assert from 'node:assert/strict'
import { execFileSync, spawnSync } from 'node:child_process'
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { after, before, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

// Builds the site with and without the operator's details: the privacy policy and the terms are drafts, so without
// PUBLIC_LEGAL_OPERATOR neither the pages nor any link to them exist.
const root = fileURLToPath(new URL('../../', import.meta.url))
const out = mkdtempSync(join(tmpdir(), 'landing-legal-'))
const site = 'https://preppa.example'

const settings = {
  PUBLIC_PLATFORM_BOT_USERNAME: 'preppa_legal_bot',
  PUBLIC_SITE_URL: site,
  PUBLIC_LEGAL_OPERATOR: '«Namuna» MChJ',
  PUBLIC_LEGAL_TIN: '123456789',
  PUBLIC_LEGAL_ADDRESS: 'Toshkent sh., Namuna koʻchasi, 1',
  PUBLIC_CONTACT_TELEGRAM: 'preppa_support',
  PUBLIC_CONTACT_PHONE: '',
  PUBLIC_CF_ANALYTICS_TOKEN: '',
}

const astro = ['astro', 'build', '--outDir']
const options = (env: Record<string, string>) => ({
  cwd: root,
  shell: process.platform === 'win32',
  env: { ...process.env, ...settings, ...env },
})

const documents = ['privacy', 'terms']
const folders = ['', 'ru/', 'en/']
const paths = folders.flatMap((folder) => documents.map((name) => `${folder}${name}/`))

function build(name: string, env: Record<string, string>) {
  const outDir = join(out, name)
  execFileSync('npx', [...astro, outDir], { ...options(env), stdio: 'pipe' })
  return (file: string) => readFileSync(join(outDir, file), 'utf8')
}

let published: (file: string) => string
let analytics: (file: string) => string
let unpublished: (file: string) => string

before(() => {
  published = build('published', {})
  analytics = build('analytics', { PUBLIC_CF_ANALYTICS_TOKEN: 'abcdefgh12345678' })
  unpublished = build('unpublished', { PUBLIC_LEGAL_OPERATOR: '' })
})
after(() => rmSync(out, { recursive: true, force: true }))

const markup = (html: string) => html.replace(/<script[\s\S]*?<\/script>|<style[\s\S]*?<\/style>/g, '')

describe('PUBLIC_LEGAL_OPERATOR is set', () => {
  it('builds both documents in every language, each naming the operator and whom to write to', () => {
    for (const path of paths) {
      const html = markup(published(`${path}index.html`))
      for (const text of ['«Namuna» MChJ', '123456789', 'Toshkent sh., Namuna koʻchasi, 1', 'https://t.me/preppa_support']) {
        assert.ok(html.includes(text), `${path}: ${text}`)
      }
      assert.ok(html.includes(`<link rel="canonical" href="${site}/${path}"`), `${path}: canonical`)
      assert.ok(html.includes(`property="og:url" content="${site}/${path}"`), `${path}: og:url`)
      // The same document in each language: hreflang and both switchers.
      const name = path.split('/').at(-2)!
      const current = path.slice(0, -`${name}/`.length)
      for (const folder of folders) {
        const lang = folder ? folder.slice(0, -1) : 'uz'
        assert.ok(html.includes(`hreflang="${lang}" href="${site}/${folder}${name}/"`), `${path}: hreflang ${lang}`)
        if (folder !== current) {
          assert.ok(html.includes(`href="/${folder}${name}/" hreflang="${lang}"`), `${path}: switcher to ${lang}`)
        }
      }
      assert.doesNotMatch(html, /href="#(qanday-ishlaydi|narx|savollar|ekranlar)"/, `${path}: sections are on the main page`)
    }
  })

  it('links the documents from every main page and lists them in the sitemap', () => {
    for (const folder of folders) {
      const html = markup(published(`${folder}index.html`))
      for (const name of documents) assert.ok(html.includes(`href="/${folder}${name}/"`), `${folder}: ${name}`)
    }
    const sitemap = published('sitemap.xml')
    for (const path of paths) assert.ok(sitemap.includes(`<loc>${site}/${path}</loc>`), path)
  })

  it('mentions analytics only when the site is built with it', () => {
    for (const folder of folders) {
      assert.doesNotMatch(published(`${folder}privacy/index.html`), /Cloudflare Web Analytics/)
      assert.match(analytics(`${folder}privacy/index.html`), /Cloudflare Web Analytics/)
    }
  })

  // The wording rules of the page hold here too.
  it('has no debt or office words', () => {
    for (const path of paths) {
      const text = markup(published(`${path}index.html`)).replace(/<[^>]+>/g, '\n')
      assert.doesNotMatch(text, /qarz|nasiya|долг|кредит|ofis|офис|\b(office|debt|credit|loan|owes?)\b/i, path)
    }
  })

  it('fails the build when a required detail is missing', () => {
    const result = spawnSync('npx', [...astro, join(out, 'broken')], { ...options({ PUBLIC_LEGAL_TIN: '' }), encoding: 'utf8' })
    assert.notEqual(result.status, 0)
    assert.match(result.stdout + result.stderr, /PUBLIC_LEGAL_TIN is required/)
  })
})

describe('PUBLIC_LEGAL_OPERATOR is not set', () => {
  it('builds no document, no link and no sitemap entry', () => {
    for (const path of paths) assert.ok(!existsSync(join(out, 'unpublished', path)), path)
    for (const folder of folders) assert.doesNotMatch(unpublished(`${folder}index.html`), /privacy|terms\//)
    assert.doesNotMatch(unpublished('sitemap.xml'), /privacy|terms/)
  })
})
