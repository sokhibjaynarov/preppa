import { afterEach, describe, expect, it, vi } from 'vitest'
import { receiptMaxSide, shrinkPhoto } from './shrinkPhoto.ts'

type Drawn = { width: number; height: number; fill: string | null; drawn: unknown[] }

/** A browser's createImageBitmap and canvas, as far as shrinkPhoto uses them; jsdom has neither. */
function fakeBrowser(bitmap: { width: number; height: number } | Error, jpegBytes = 1000) {
  const canvas: Drawn = { width: 0, height: 0, fill: null, drawn: [] }
  const close = vi.fn()
  vi.stubGlobal(
    'createImageBitmap',
    vi.fn(async () => {
      if (bitmap instanceof Error) throw bitmap
      return { ...bitmap, close }
    }),
  )
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation(function (this: HTMLCanvasElement) {
    canvas.width = this.width
    canvas.height = this.height
    return {
      set fillStyle(value: string) {
        canvas.fill = value
      },
      fillRect: vi.fn(),
      drawImage: (...args: unknown[]) => canvas.drawn.push(args),
    } as unknown as CanvasRenderingContext2D
  })
  vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation((callback, type) => callback(new Blob([new Uint8Array(jpegBytes)], { type })))
  return { canvas, close }
}

const photo = (bytes: number, name = 'IMG_0042.HEIC.jpg', type = 'image/jpeg') => new File([new Uint8Array(bytes)], name, { type })

describe('shrinkPhoto', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
  })

  it('makes a camera photo a JPEG of at most 1600 px on its longest side, orientation applied', async () => {
    const { canvas, close } = fakeBrowser({ width: 4032, height: 3024 })
    const original = photo(5_000_000)

    const sent = await shrinkPhoto(original)

    expect(receiptMaxSide).toBe(1600)
    expect(createImageBitmap).toHaveBeenCalledWith(original, { imageOrientation: 'from-image' })
    expect([canvas.width, canvas.height]).toEqual([1600, 1200])
    expect(canvas.fill).toBe('white')
    expect(sent.type).toBe('image/jpeg')
    expect(sent.name).toBe('IMG_0042.HEIC.jpg')
    expect(sent.size).toBe(1000)
    expect(close).toHaveBeenCalled()
  })

  it('scales a tall screenshot by its height', async () => {
    const { canvas } = fakeBrowser({ width: 1179, height: 2556 })
    const sent = await shrinkPhoto(photo(900_000, 'Screenshot.png', 'image/png'))
    expect([canvas.width, canvas.height]).toEqual([738, 1600])
    expect(sent.name).toBe('Screenshot.jpg')
  })

  it('keeps a small picture whose JPEG would be bigger', async () => {
    fakeBrowser({ width: 900, height: 1200 }, 80_000)
    const original = photo(44_000, 'chek.png', 'image/png')
    expect(await shrinkPhoto(original)).toBe(original)
  })

  it('re-encodes a small picture when that makes it smaller (and drops its EXIF)', async () => {
    fakeBrowser({ width: 900, height: 1200 }, 120_000)
    const sent = await shrinkPhoto(photo(400_000, 'chek.jpg'))
    expect(sent.size).toBe(120_000)
  })

  it('sends what the browser cannot decode as it is: the server decides', async () => {
    fakeBrowser(new DOMException('The source image could not be decoded.', 'InvalidStateError') as unknown as Error)
    const original = photo(3_000_000, 'IMG_1.heic', 'image/heic')
    expect(await shrinkPhoto(original)).toBe(original)
  })

  it('sends the file as it is where createImageBitmap does not exist', async () => {
    vi.stubGlobal('createImageBitmap', undefined)
    const original = photo(3_000_000)
    expect(await shrinkPhoto(original)).toBe(original)
  })
})
