// Regenerates the 1200×630 Open Graph images from their SVG sources: `npm run og`.
// scripts/og.svg → public/og.png (Uzbek page /), scripts/og-ru.svg → public/og-ru.png (Russian page /ru/),
// scripts/og-en.svg → public/og-en.png (English page /en/).
// The phone's screen is the real Mini App screenshot of that language (public/shots/<lang>/cust-menu.webp), put into
// the SVG's {{screen}} as a PNG data URI. Text falls back to Noto Sans where Segoe UI is missing (Linux).
import { readFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import sharp from 'sharp'

const images = [
  { source: './og.svg', screen: '../public/shots/uz/cust-menu.webp', target: '../public/og.png' },
  { source: './og-ru.svg', screen: '../public/shots/ru/cust-menu.webp', target: '../public/og-ru.png' },
  { source: './og-en.svg', screen: '../public/shots/en/cust-menu.webp', target: '../public/og-en.png' },
]

const path = (relative) => fileURLToPath(new URL(relative, import.meta.url))

for (const { source, screen, target } of images) {
  const png = await sharp(path(screen)).resize({ width: 472 }).png().toBuffer()
  const svg = (await readFile(path(source), 'utf8')).replace('{{screen}}', `data:image/png;base64,${png.toString('base64')}`)
  const info = await sharp(Buffer.from(svg), { density: 72 })
    .resize(1200, 630)
    .png({ compressionLevel: 9, palette: true, quality: 90 })
    .toFile(path(target))

  console.log(`${target.split('/').at(-1)}: ${info.width}×${info.height}, ${Math.round(info.size / 1024)} KB`)
}
