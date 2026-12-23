import { useState } from 'react'
import { Icon } from './Icon.tsx'

type PhotoProps = {
  name: string
  url: string | null
  width: number
  height: number
  /** The size and the corners, and the size of the letter. */
  className: string
  /** What only the photo has: a sold out dish's is pale, a letter that pale could not be read. */
  photo?: string
  /** The colors of the tile with the letter. */
  tile?: string
  /** `false`: it stands at the top of the screen. */
  lazy?: boolean
}

/**
 * A photo of a dish or of the cook. Without one, or when it does not load (a weak connection), a tile of the same size with
 * the first letter of the name: nothing moves, and the browser's mark of a broken picture is not seen. Decorative: the name
 * always stands next to it.
 */
export function Photo({ name, url, width, height, className, photo = '', tile = 'bg-tg-button/15 text-tg-link-ink', lazy = true }: PhotoProps) {
  const [failed, setFailed] = useState<string | null>(null)
  if (url !== null && url !== failed) {
    return <img src={url} alt="" width={width} height={height} loading={lazy ? 'lazy' : undefined} decoding="async" onError={() => setFailed(url)} className={`${className} ${photo} object-cover`} />
  }
  return (
    <span aria-hidden="true" className={`${className} ${tile} grid place-items-center font-bold`}>
      {Array.from(name.trim())[0]?.toUpperCase() ?? <Icon name="dish" />}
    </span>
  )
}
