// Regenerates public/og.png (1200×630) from scripts/og.svg: `npm run og`.
import { fileURLToPath } from 'node:url'
import sharp from 'sharp'

const source = fileURLToPath(new URL('./og.svg', import.meta.url))
const target = fileURLToPath(new URL('../public/og.png', import.meta.url))

const info = await sharp(source, { density: 72 })
  .resize(1200, 630)
  .png({ compressionLevel: 9, palette: true, quality: 90 })
  .toFile(target)

console.log(`og.png: ${info.width}×${info.height}, ${Math.round(info.size / 1024)} KB`)
