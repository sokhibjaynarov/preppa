// Regenerates the 1200×630 Open Graph images from their SVG sources: `npm run og`.
// scripts/og.svg → public/og.png (Uzbek page /), scripts/og-ru.svg → public/og-ru.png (Russian page /ru/).
import { fileURLToPath } from 'node:url'
import sharp from 'sharp'

const images = [
  { source: './og.svg', target: '../public/og.png' },
  { source: './og-ru.svg', target: '../public/og-ru.png' },
]

for (const { source, target } of images) {
  const info = await sharp(fileURLToPath(new URL(source, import.meta.url)), { density: 72 })
    .resize(1200, 630)
    .png({ compressionLevel: 9, palette: true, quality: 90 })
    .toFile(fileURLToPath(new URL(target, import.meta.url)))

  console.log(`${target.split('/').at(-1)}: ${info.width}×${info.height}, ${Math.round(info.size / 1024)} KB`)
}
