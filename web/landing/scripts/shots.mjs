// Turns the Mini App screens (390×844 at 2x PNG) into the page's pictures: 640 px wide WebP under public/shots/<lang>/.
//   node scripts/shots.mjs <png dir> <lang>
// The screens of every language come from web/miniapp/e2e/landingShots.e2e.ts (LANDING_LANG, LANDING_SHOTS_DIR); see CREDITS.md.
// tests/unit/assets.test.ts keeps each file under 60 KB and the languages in step.
import { mkdir } from 'node:fs/promises'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import sharp from 'sharp'

const names = ['cook-bugun', 'cook-mijozlar', 'cook-xulosa', 'cust-cart', 'cust-menu']
const [source, lang] = process.argv.slice(2)
if (!source || !lang) throw new Error('usage: node scripts/shots.mjs <png dir> <lang>')

const target = fileURLToPath(new URL(`../public/shots/${lang}/`, import.meta.url))
await mkdir(target, { recursive: true })

for (const name of names) {
  const info = await sharp(join(source, `${name}.png`))
    .resize({ width: 640, height: 1385, fit: 'fill' })
    .webp({ quality: 80, effort: 6 })
    .toFile(join(target, `${name}.webp`))
  console.log(`${lang}/${name}.webp: ${info.width}×${info.height}, ${Math.round(info.size / 1024)} KB`)
}
