import assert from 'node:assert/strict'
import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { describe, it } from 'node:test'
import { fileURLToPath } from 'node:url'
import { PAYMENT_APPS, PAYMENT_APP_LOGOS } from '../../src/lib/landing-config.ts'

// Page weight guard: the pictures are webp, sized for 2x, and small (public/shots, public/food).
const publicDir = fileURLToPath(new URL('../../public/', import.meta.url))
const langs = ['uz', 'ru', 'en']
const folders = [...langs.map((lang) => `shots/${lang}`), 'food']
const files = folders.flatMap((folder) => readdirSync(join(publicDir, folder)).map((name) => join(folder, name)))

describe('landing pictures', () => {
  it('are there', () => {
    assert.ok(files.length >= 20, files.join(', '))
  })

  it('has the same Mini App screens in Uzbek, Russian and English (public/shots/uz, ru, en)', () => {
    const names = (lang: string) => readdirSync(join(publicDir, 'shots', lang)).sort()
    assert.deepEqual(names('ru'), names('uz'))
    assert.deepEqual(names('en'), names('uz'))
    assert.deepEqual(names('uz'), ['cook-bugun.webp', 'cook-mijozlar.webp', 'cook-xulosa.webp', 'cust-cart.webp', 'cust-menu.webp'])
  })

  it('are webp, each at most 60 KB', () => {
    for (const file of files) {
      assert.match(file, /\.webp$/, file)
      const { size } = statSync(join(publicDir, file))
      assert.ok(size <= 60 * 1024, `${file} is ${Math.round(size / 1024)} KB`)
    }
  })

  it('weigh at most 400 KB together on one page (its own language and the food photos)', () => {
    for (const lang of langs) {
      const own = files.filter((file) => file.startsWith('food') || file.startsWith(join('shots', lang)))
      const total = own.reduce((sum, file) => sum + statSync(join(publicDir, file)).size, 0)
      assert.ok(total <= 400 * 1024, `${lang}: ${Math.round(total / 1024)} KB`)
    }
  })

  it('are no wider than 2x of the biggest place they are shown (phone 330 px, photo 360 px)', () => {
    for (const file of files) {
      const bytes = readFileSync(join(publicDir, file))
      assert.equal(bytes.subarray(0, 4).toString(), 'RIFF', file)
      assert.equal(bytes.subarray(8, 12).toString(), 'WEBP', file)
      const format = bytes.subarray(12, 16).toString()
      let width: number
      if (format === 'VP8 ') width = bytes.readUInt16LE(26) & 0x3fff
      else if (format === 'VP8L') width = (bytes.readUInt16LE(21) & 0x3fff) + 1
      else width = (bytes.readUIntLE(24, 3) + 1)
      assert.ok(width <= 800, `${file} is ${width} px wide`)
    }
  })
})

// Step 19c: every payment app has its logo at public/pay/<id>.svg, shown as an <img>: a plain, self-contained SVG
// (no script, no event handler, nothing loaded from elsewhere), small.
describe('payment app logos', () => {
  const svg = (id: string) => readFileSync(join(publicDir, 'pay', `${id}.svg`), 'utf8')

  it('exist for every app and nothing else is in public/pay', () => {
    assert.deepEqual(readdirSync(join(publicDir, 'pay')).sort(), ['alif.svg', 'click.svg', 'paylov.svg', 'payme.svg', 'uzum.svg'])
  })

  it('are self-contained SVGs with a viewBox, each at most 20 KB', () => {
    for (const id of PAYMENT_APPS) {
      const text = svg(id)
      assert.match(text, /<svg[^>]*\sviewBox="[^"]+"/, id)
      assert.doesNotMatch(text, /<script|<foreignObject|\son[a-z]+\s*=|@import|url\(\s*['"]?(https?:|\/\/)|href="(https?:|\/\/)/i, id)
      assert.ok(Buffer.byteLength(text) <= 20 * 1024, `${id}.svg is ${Math.round(Buffer.byteLength(text) / 1024)} KB`)
    }
  })

  it('get width and height attributes with the viewBox ratio (no layout shift while they load)', () => {
    for (const id of PAYMENT_APPS) {
      const [, , width, height] = svg(id).match(/viewBox="([^"]+)"/)![1].trim().split(/[\s,]+/).map(Number)
      assert.deepEqual(PAYMENT_APP_LOGOS[id], { width: Math.round(width), height: Math.round(height) }, id)
    }
  })
})
