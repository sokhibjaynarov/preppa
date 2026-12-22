import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, relative, sep } from 'node:path'
import { after, before, describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'

// Builds the site and compares sitemap.xml with the HTML pages that were really written.
const root = fileURLToPath(new URL('../../', import.meta.url))
const site = 'https://preppa.example'
const out = mkdtempSync(join(tmpdir(), 'landing-sitemap-'))

before(() => {
  execFileSync('npx', ['astro', 'build', '--outDir', out], {
    cwd: root,
    stdio: 'pipe',
    shell: process.platform === 'win32',
    env: { ...process.env, PUBLIC_PLATFORM_BOT_USERNAME: 'preppa_sitemap_bot', PUBLIC_SITE_URL: site, PUBLIC_LEGAL_OPERATOR: '' },
  })
})
after(() => rmSync(out, { recursive: true, force: true }))

const builtUrls = () =>
  (readdirSync(out, { recursive: true }) as string[])
    .filter((file) => file.endsWith('index.html'))
    .map((file) => `${site}/${relative(out, join(out, file)).split(sep).join('/').replace(/index\.html$/, '')}`)
    .sort()

describe('sitemap.xml and robots.txt', () => {
  it('lists every built page with its absolute URL, each with its languages', () => {
    const xml = readFileSync(join(out, 'sitemap.xml'), 'utf8')
    const locations = [...xml.matchAll(/<loc>([^<]+)<\/loc>/g)].map((match) => match[1]!).sort()
    assert.deepEqual(locations, builtUrls())
    for (const entry of xml.split('<url>').slice(1)) {
      const hreflangs = [...entry.matchAll(/hreflang="([^"]+)" href="([^"]+)"/g)].map((match) => [match[1], match[2]])
      assert.deepEqual(hreflangs.map(([lang]) => lang), ['uz', 'ru', 'en', 'x-default'])
      for (const [, href] of hreflangs) assert.ok(locations.includes(href!), href)
    }
  })

  it('names the sitemap in robots.txt and lets every page be read', () => {
    assert.equal(readFileSync(join(out, 'robots.txt'), 'utf8'), `User-agent: *\nAllow: /\n\nSitemap: ${site}/sitemap.xml\n`)
  })
})
