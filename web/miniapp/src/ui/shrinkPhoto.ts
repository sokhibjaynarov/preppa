/**
 * A receipt photo is made small on the phone before it is sent (owner, 2026-12-08): a 3–8 MB camera picture becomes a
 * JPEG of at most `maxSide` px on its longest side, a few hundred KB on mobile data. The server re-encodes it anyway
 * (1600 px WebP, no metadata), so the same `maxSide` loses nothing it would keep. Drawing to a canvas also drops the
 * EXIF data, GPS included, before anything leaves the phone; the EXIF orientation is applied to the pixels.
 *
 * Anything the browser cannot decode or encode (an unknown format, no `createImageBitmap`, a canvas that gives no blob)
 * is sent as it is: the server decides, as before. A picture already small enough whose JPEG would be bigger is sent as
 * it is too.
 */
export const receiptMaxSide = 1600
const quality = 0.9

export async function shrinkPhoto(file: File, maxSide = receiptMaxSide): Promise<File> {
  if (typeof createImageBitmap !== 'function') return file
  let bitmap: ImageBitmap
  try {
    bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' })
  } catch {
    return file
  }

  try {
    const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height))
    const width = Math.max(1, Math.round(bitmap.width * scale))
    const height = Math.max(1, Math.round(bitmap.height * scale))
    const canvas = document.createElement('canvas')
    canvas.width = width
    canvas.height = height
    const context = canvas.getContext('2d')
    if (!context) return file
    // JPEG has no transparency: a PNG screenshot with alpha gets a white page, not a black one.
    context.fillStyle = 'white'
    context.fillRect(0, 0, width, height)
    context.drawImage(bitmap, 0, 0, width, height)
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', quality))
    if (!blob || (scale === 1 && blob.size >= file.size)) return file
    return new File([blob], `${file.name.replace(/\.[^.]*$/, '') || 'chek'}.jpg`, { type: 'image/jpeg', lastModified: file.lastModified })
  } finally {
    bitmap.close()
  }
}
